# Benchmarks da Tarefa 07

Execute em Release, sem debugger, num terminal da raiz do checkout. Os cenários devem rodar um de cada vez, com o mesmo SDK para a referência e a implementação. Para repetir a referência, use uma cópia de `8b03321` com esta pasta `benchmarks` aplicada. Use um banco SQLite temporário em cada ensaio. O arquivo `YuGiOh-Unrestricted/game.db` contém três usuários e 321 cartas e é reservado ao uso normal da aplicação.

```powershell
$bench = Join-Path ([System.IO.Path]::GetTempPath()) ("ygo-benchmark-" + [Guid]::NewGuid())
New-Item -ItemType Directory -Path $bench | Out-Null
$env:ConnectionStrings__Default = "Data Source=$bench/fallback.sqlite;Foreign Keys=True"
dotnet run -c Release --project benchmarks/YuGiOh-Unrestricted.Benchmarks -- "$bench/results.json" current
dotnet run -c Release --project benchmarks/YuGiOh-Unrestricted.Benchmarks -- "$bench/phases.json" current phases
dotnet run -c Release --project benchmarks/YuGiOh-Unrestricted.Benchmarks -- "$bench/imports.json" current imports
```

Use `baseline` no checkout de referência. O modo `quick` reduz dados e repetições para validar o harness. Os resultados desse modo não são comparáveis aos da rodada completa. O processo cria e limpa suas próprias bases SQLite. A instrumentação conta comandos EF concluídos e seus tempos, sem exportar parâmetros, SQL de sessões, tokens ou dados individuais. CPU, memória e alocações incluem host, cliente, serialização e instrumentação. A modalidade é TestServer usando SignalR LongPolling com payload JSON. Os bytes de transporte são os corpos HTTP observados pelo cliente. As medições não incluem cabeçalhos HTTP ou TCP.

O perfil de rajada executa um conjunto fixo de compras, embaralhamento, vida, dado, moeda, movimentos, autorização, visão e fechamento em todas as salas. O perfil moderado adiciona uma pausa de 100 ms entre as primeiras oito ações de cada jogador. O leve usa 600 ms. O perfil de interrupção para um cliente .NET e o conecta de novo, sem simular uma falha de WebSocket. O ensaio de navegador fecha um WebSocket real. A numeração das partidas é local, a seleção de interrupções usa uma sala a cada cinco e o microbenchmark usa semente `7`. As ordens aleatórias válidas do jogo são verificadas por invariantes e não por resultados fixos de sorteio.

O progresso por nível começa em 1 sala e tenta 5, 10, 25, 50 e 100. A rodada para após resultado com falha, p95 de comando acima de 2 s ou working set observado acima de 1,4 GB. A retenção de teste usa 3 s e a limpeza roda a cada 1 s. O ensaio `phases` mede cinco salas nos estados de preparação, ativo, parado, com 500 novos eventos, encerrado, retido e encerrado pela limpeza. O modo `imports` pré-carrega 50 mil cartas sintéticas e repete somente as séries de importação. Nenhuma coleta forçada participa das medições principais.

## Edge e circuitos Blazor

Use Node.js 24, Edge e uma pasta nova para cada execução. As migrations precisam ser aplicadas ao caminho abaixo antes de chamar o script. O script adiciona mil cartas sintéticas, cadastra contas temporárias e abre contextos separados para as duas perspectivas. Mantém um proxy HTTP/WebSocket somente em loopback. Os ensaios incluem pesquisa e renderização de catálogo, permissões, 120 comandos consecutivos de moeda, reload, interrupção, reconexão e expiração.

```powershell
$edgeRun = Join-Path $bench 'edge'
New-Item -ItemType Directory -Path $edgeRun | Out-Null
$env:ConnectionStrings__Default = "Data Source=$edgeRun/browser.sqlite;Foreign Keys=True"
dotnet tool restore
dotnet build YuGiOh-Unrestricted.sln -c Release
dotnet ef database update --configuration Release --project YuGiOh-Unrestricted.Infrastructure --startup-project YuGiOh-Unrestricted --no-build --connection $env:ConnectionStrings__Default
node benchmarks/browser/run-browser.mjs $edgeRun (Get-Location).Path 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'
```

O resultado `browser-metrics.json` inclui medidas de DOM, tarefas do motor do navegador e corpos dos frames WebSocket vistos pelo DevTools. `smoke.json` informa os passos executados. As credenciais sintéticas do operador usadas no subprocesso ficam no diretório temporário até o término do runner, que remove o arquivo. Capturas e dados sintéticos não devem ser incluídos no relatório.

## Comparação estruturada

Combine os resultados completos pelo script abaixo. O JSON de ambiente deve informar CPU, núcleos, processadores lógicos, RAM, sistema operacional e SDK. Os pares de navegador, fases e reensaio isolado de importação são opcionais. Quando o comparador recebe o reensaio, ele usa essa série na comparação de importação e conserva as medições da rodada completa em `importRetest.fullRun`. O comparador mantém medições individuais, calcula medianas, diferenças e faixas observadas, e não converte sobreposição em ganho comprovado.

```powershell
node benchmarks/compare.mjs before.json after.json environment.json comparison.json browser-before.json browser-after.json phases-before.json phases-after.json imports-before.json imports-after.json
```

## Validação complementar da Tarefa 07.1

O modo `stability` inicia a aplicação real em Kestrel de loopback num subprocesso, usa um SQLite recém-migrado e mede clientes e servidor separadamente. Rode as séries e o teste prolongado um de cada vez, em Release.

```powershell
dotnet run -c Release --project benchmarks/YuGiOh-Unrestricted.Benchmarks -- stability "$bench/suite.json" suite
dotnet run -c Release --project benchmarks/YuGiOh-Unrestricted.Benchmarks -- stability "$bench/soak.json" soak 30
```

O modo `quick` valida a bancada com duas salas. Os modos completos registram amostras intermediárias em `*.progress.jsonl`; o JSON final inclui expiração, estabilização e integridade. O ensaio de estabilidade usa 25 salas por ciclo, com histórico adicional em ciclos alternados de cinco, e duração em minutos. Os perfis mantêm o deadline de 20 segundos por comando e pela espera do snapshot. A amostragem de estruturas do servidor ocorre a cada 600 ms e pode deixar passar picos mais curtos.

O perfil lento limita o TCP do servidor para um destinatário a, no máximo, 1.024 bytes por 250 ms. Ele mede os bytes que chegaram ao destino, a latência do adversário, os comandos das outras salas e o estado recuperado depois de cortar o socket. O benchmark confirma integridade dos logs e isolamento usando contas sintéticas. A validação de circuito completo continua no runner do Edge descrito acima.

O comparador usa os dois JSONs de carga, as métricas do Edge, os dados locais de ambiente e a referência histórica da Tarefa 07.

```powershell
node benchmarks/compare-stability.mjs "$bench/suite.json" "$bench/soak.json" "$edgeRun/browser-metrics.json" "$bench/hardware.json" docs/tarefa-07-benchmarks.json "$bench/comparison.json"
```
