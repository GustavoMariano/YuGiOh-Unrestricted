# Tarefa 08 · Qualidade de código e arquitetura

## 1. Resumo executivo

A revisão separou a montagem do host das rotas de escrita de decks, o planejamento dos comandos do estado de duelo e a apresentação de `Battle` do ciclo da conexão. Consolidou também a conferência do vínculo no hub e a consulta de composição do deck para edição. Foram retirados três tipos legados sem consumidores. As alterações mantêm o servidor em processo único e preservam os pontos de decisão e validação do produto.

## 2. Mapeamento da arquitetura atual

```mermaid
flowchart LR
    Web["Web · Blazor, HTTP e composição"]
    Hubs["Hubs · SignalR e runtime"]
    Infra["Infrastructure · EF Core, SQLite e serviços"]
    Core["Core · entidades, regras de deck e protocolo"]
    Tests["Tests e benchmarks"]
    Tests --> Web
    Web --> Core
    Web --> Hubs
    Web --> Infra
    Hubs --> Infra
    Hubs --> Core
    Infra --> Core
```

O grafo de referências de projetos é acíclico. Os quatro projetos do produto têm papéis distintos. Testes e benchmarks usam o host como ponto de entrada. A solução continua em .NET 10, com Blazor Server, SignalR, EF Core e SQLite.

| Área | Responsabilidade e ciclo de vida |
| --- | --- |
| Web | `Program.cs` compõe serviços, filtros, middleware e endpoints. Blazor representa a interface em um circuito com presença e autenticação com escopo próprio. `Battle` abre uma conexão interna ao GameHub e descarta seu transporte quando o circuito ou a página deixa de participar. |
| Autenticação | HTTP e circuito revalidam as sessões persistidas. O cliente .NET da página apresenta um bearer com finalidade de conexão ao jogo. A política HTTP, o hub, o runtime e a entrega verificam pontos distintos do ciclo. |
| Runtime | `GameHub` identifica o vínculo atual e delega mutações. O singleton `MatchRuntime` mantém um estado por sala, serializa operações pelo gate e coordena entrega e expiração. O worker por destinatário transmite `DuelView`; o agregado e as cartas ocultas continuam restritos ao servidor. |
| Persistência | `IDbContextFactory<GameDbContext>` cria contextos curtos. Serviços de catálogo e decks usam escopo e preservam transações de escrita. O banco mantém contas, sessões, cartas, decks, assentos e estado operacional. O tabuleiro ativo e o log público permanecem no runtime. |
| Modelo e protocolo | Entidades EF representam registros persistidos. Comandos, recibos, projeções e intervalos de log definem o contrato do hub. A projeção seleciona os dados por destinatário na mesma coordenação do runtime que protege as mutações. |

A revisão usou as conclusões e os contratos registrados nas Tarefas 01 a 07.1. A separação em processos da Tarefa 07.1 pertence ao benchmark. O custo de sessão observado naquela etapa é relevante para diagnóstico, com as validações mantidas em cada fronteira. [Tarefa 01](tarefa-01-modernizacao.md) · [Tarefa 02](tarefa-02-autenticacao-seguranca.md) · [Tarefa 03](tarefa-03-autorizacao-permissoes-privacidade.md) · [Tarefa 04](tarefa-04-integridade-banco-dados.md) · [Tarefa 05](tarefa-05-integridade-duelos.md) · [Tarefa 06](tarefa-06-concorrencia-reconexao.md) · [Tarefa 07](tarefa-07-desempenho.md) · [Tarefa 07.1](tarefa-07-01-validacao-desempenho.md).

## 3. Problemas identificados e respectivas severidades

| Severidade | Problema | Consequência |
| --- | --- | --- |
| Média | Planejamento das ações em `DuelState` e modelo de plano no arquivo do tabuleiro | Para conferir a referência, a origem e a revisão capturada de um comando, era necessário cruzar o agregado e as estruturas físicas. |
| Média | `Battle` com lógica interativa no Razor e ciclo de ligação, projeção e recuperação no code-behind | Rastrear o estado da tela e o descarte de conexão exigia alternar entre markup, preparação e recuperação. O prazo e a classificação de exceções de transporte apareciam em três caminhos. Corresponde à parte remanescente de I23 na auditoria inicial. |
| Média | Repetição do controle do vínculo em `GameHub` | Havia três invocações com validação muito semelhante e dois caminhos repetindo a leitura direta do item da conexão. A repetição torna mais difícil conferir consistência em mudanças futuras de autorização. |
| Baixa | Definições de rotas de edição em `Program.cs` e consulta de edição repetida no serviço | A leitura da composição do host incluía detalhes de formulário. Adicionar e remover cópias repetiam a seleção do mesmo deck por proprietário. |
| Baixa | `Player` legado e duas declarações duplicadas de enums de posição e zona | Os tipos concorriam em nome ou propósito com o modelo de combate atual e dificultavam a identificação do protocolo vigente. Parte de I28. |

Nenhum desses achados é uma alteração de regra de jogo. A revisão preserva o fluxo existente de cada operação.

## 4. Refatorações realizadas e justificativas

- `DuelPlan` reúne a seleção do alvo, o levantamento das cartas e zonas e as revisões que o plano captura. O agregado continua a aplicar o plano, registrar log e gerenciar permissões, revisões e fases. A projeção e suas regras de acesso permanecem no mesmo caminho sob o gate.
- `Battle.razor` concentra markup, `Battle.razor.cs` concentra o estado da apresentação e `Battle.Connection.cs` concentra ciclo de ligação, envio e recuperação do histórico. A conclusão da sincronização tem um método próprio com a mesma sequência de geração, buffer, recibo e renderização. O prazo de oito segundos e a classificação de exceções são compartilhados entre os três usos.
- `GameHub` usa um único caminho para consultar o roster e conferir o vínculo quando necessário. O código continua exigindo sessão antes da busca. `Execute` e `ReadLog` continuam verificando o vínculo antes de usar seu código. `RequestSync` continua consultando o código informado antes de confrontar a sala. Nenhuma consulta de sessão foi suprimida.
- `DeckEndpoints` mapeia as quatro rotas existentes no grupo original, preservando autenticação, filtro antiforgery, tratamento de deck indisponível e redirects. `DeckService` reutiliza a consulta do deck e sua composição já filtrada pelo proprietário para inclusão e remoção. As transações seguem nas duas operações.
- `Player`, `Models.Enums.ZoneType` e `Models.Enums.DeckPosition` foram retirados após inspeção de referências de C#, Razor, mapeamento EF, protocolo e usos por reflexão no harness. Os contratos do hub usam os enums no namespace `Models`. A rota Razor `/decks/create`, o serviço de busca completa e a listagem completa de decks continuam disponíveis por seus usos diretos ou de benchmark.

## 5. Comparação estrutural antes e depois

| Componente | Antes | Depois |
| --- | --- | --- |
| `Program.cs` | 117 linhas, com quatro handlers de decks | 83 linhas e mapeamento delegado para `DeckEndpoints` |
| `DuelState.cs` | 403 linhas, com resolução do plano | 345 linhas, com aplicação e estado em um lugar e criação do plano em `DuelPlan` |
| `DuelBoard.cs` | 194 linhas, com plano e permissão ao lado do tabuleiro | 164 linhas dedicadas às estruturas de cartas, zonas e assentos |
| `Battle.razor` | 249 linhas, incluindo o bloco C# de estado e interação | 196 linhas de template e diretivas, com a apresentação em 75 linhas de code-behind e o ciclo de conexão em um arquivo separado |
| Operações da página `Battle` | Três criações locais de prazo e três filtros equivalentes de falha | Uma fábrica de prazo por ligação e um predicado compartilhado |

Além dos testes, a comparação de fonte conferiu o mesmo template Razor, o conteúdo dos quatro handlers trasladados e a equivalência textual do planejador após trocar o ponto de entrada e o parâmetro da lista de assentos.

## 6. Arquivos e componentes modificados

- **Web:** `Program.cs`, `DeckEndpoints.cs`, `Pages/Battle.razor`, `Pages/Battle.razor.cs` e `Pages/Battle.Connection.cs`.
- **Hubs e runtime:** `GameHub.cs`, `Runtime/DuelState.cs`, `Runtime/DuelBoard.cs` e `Runtime/DuelPlan.cs`.
- **Persistência:** `Services/Implementations/DeckService.cs`.
- **Tipos legados retirados do Core:** `Models/Player.cs`, `Models/Enums/EZoneType.cs` e `Models/Enums/EDeckPosition.cs`.
- **Relatório:** `docs/tarefa-08-qualidade-arquitetura.md`.

## 7. Problemas mantidos e respectivas justificativas

- A validação de sessão ocorre em fronteiras com diferentes responsabilidades e momentos de revogação. O custo observado em 07.1 fica documentado. Qualquer redução de custo deve preservar prova de vínculo, revisão, revogação e autorização por destinatário.
- `DuelState` ainda reúne o fluxo de execução e a aplicação das ações. O mesmo gate protege transições, recibos, permissões e log. Uma decomposição adicional sem um caso concreto multiplicaria superfícies de mutação. `DuelDelivery` continua isolando o envio e o descarte de cada destinatário.
- `AccountEndpoints` distingue entrada inválida da indicação genérica de cadastro concluído. `AccountService` valida suas próprias chamadas. As duas fronteiras têm consumidores e mensagens diferentes. Os requisitos de credenciais e sessão permanecem os atuais.
- Os testes unitários executam regras e invariantes com sementes, enquanto os testes de integração exercitam o host, o SQLite, o vínculo de sala, o canal real do hub e a presença. O uso de relógio controlado nas verificações de expiração e de bancos separados ajuda a manter o isolamento. A ordem de envio e descarte é coberta junto dos casos de concorrência e revogação. A revisão preservou as asserções existentes.

## 8. Testes automatizados

Restore, build e suíte completa foram executados em Debug e Release. Os builds passaram com zero warnings e zero erros. Foram 134 testes aprovados em cada configuração, sem falhas ou skips, incluindo os 1.080 passos de invariantes em três sementes por execução. A auditoria de cobertura priorizou os casos existentes de autorização, privacidade, obsolescência de pedidos, conservação, atomicidade, ordenação de projeções, reconexão, revogação, expiração e edição de decks. Os testes foram mantidos com as mesmas asserções.

A auditoria NuGet de dependências diretas e transitivas reportou zero vulnerabilidades nos cinco projetos da solução e no projeto de benchmark. O restore direcionado aos testes reescreveu um manifesto local que ainda apontava para um cache relativo da primeira tentativa. O diretório temporário foi retirado do checkout.

## 9. Validação funcional

Os 19 cenários passaram no Edge 159.0.4402.55 com Kestrel em loopback, dois jogadores em contextos independentes e um SQLite temporário. A rodada percorreu cadastro e login, importação autorizada, catálogo paginado, criação e edição de decks, criação e início de partida, compra, movimentos, permissões, visualizações temporárias, jogadas, log, reconexão com interrupção de WebSocket, troca de aba, logout, expiração e encerramento.

O catálogo sintético com mil cartas exibiu 50 itens por página. O cenário de 120 ações confirmou 160 eventos disponíveis e 50 linhas de log no DOM. O banco do navegador passou em `integrity_check` e `foreign_key_check`, com sete migrations. O EF Core confirmou que não há mudanças de modelo pendentes.

## 10. Avaliação de regressões de desempenho

A comparação roda de forma sequencial no mesmo computador, em Release, com subprocesso Kestrel, banco sintético e WebSockets. Foi usado o modo curto de rotação da Tarefa 07.1 com 25 salas por ciclo, cinco reconexões e o ciclo de histórico adicional identificado separadamente. A aplicação e o harness foram recompilados em cada revisão. Esse recorte exercita o hub, o planejamento, as projeções, a recuperação e o descarte que cercam as alterações.

```powershell
dotnet run -c Release --project benchmarks/YuGiOh-Unrestricted.Benchmarks -- stability "$bench/t08.json" soak 1.25
```

O computador usa Windows 11 Pro, Ryzen 5 3600 com 12 processadores lógicos e SDK 10.0.405. Cada coluna usa os três primeiros ciclos moderados com 650 comandos e histórico de 29 eventos, sem misturar o ciclo inicial de 810 comandos e 189 eventos. O segundo par inverteu a ordem. A revisão inicial foi recompilada a partir de uma exportação de `8cc261b`, e a branch permaneceu a mesma.

| Medida, mediana de três ciclos | Referência → refatoração | Ordem invertida, refatoração → referência |
| --- | ---: | ---: |
| p95 do ack | 390 → 435 ms | 447 → 482 ms |
| Faixa do p95 do ack | 386–407 → 434–481 ms | 440–476 → 468–510 ms |
| p99 do ack | 744 → 657 ms | 879 → 1.012 ms |
| p95 até a atualização | 467 → 432 ms | 538 → 491 ms |
| Throughput | 74,4 → 68,8 comandos/s | 66,9 → 65,1 comandos/s |
| CPU acumulada do servidor na janela ativa | 47,5 → 67,0 s | 76,2 → 76,2 s |
| Faixa de CPU | 46,8–49,7 → 61,3–67,9 s | 70,2–80,6 → 72,3–76,7 s |
| Alocação do servidor | 395,1 → 399,6 MB | 398,3 → 399,9 MB |
| Statements SQL | 5.218 → 5.323 | 5.316 → 5.328 |
| Statements que tocam sessões | 4.238 → 4.343 | 4.336 → 4.348 |

O aumento de CPU e p95 do primeiro par não se repetiu quando a ordem foi invertida. A latência de entrega oscilou em direções diferentes. As faixas do segundo par se sobrepõem para CPU, SQL e p95 de ack. Não foi confirmada uma regressão reproduzível neste recorte. As quatro execuções completaram 450/450 partidas e 90 retomadas, com até uma projeção na fila amostrada por conexão e zero salas ou entregas remanescentes após a expiração. O ensaio curto adicional passou com WebSockets, LongPolling e limitação real do destinatário.

Os resultados se referem a clientes diretos e ao ambiente da execução. O teste de navegador confirmou o fluxo em dois circuitos. O ensaio prolongado de 30 minutos, a carga de 50 salas e a capacidade com dezenas de navegadores não fazem parte desta comparação.

## 11. Recomendações que dependem da aprovação do responsável pelo produto

O armazenamento das partidas ativas e do histórico em memória implica perda desse estado em reinícios do host. Tornar uma partida retomável entre reinícios exigiria uma decisão explícita sobre a retenção e o acesso ao histórico. A meta operacional atual permanece a definida no escopo da Tarefa 07.1.

## 12. Estado final do Git

A branch `Codex` partiu limpa em `8cc261b`. Foram preservados o HEAD e o índice. O banco definitivo permaneceu fora dos hosts de teste e benchmark. O hash SHA-256 foi conferido antes e depois da validação.

`git diff --check` e a revisão de espaços dos arquivos novos passaram. As migrations históricas continuam com o mesmo conteúdo.

## 13. Conclusão

A organização do código expõe melhor as fronteiras de formulário, planejamento, vínculo e conexão, com os mesmos contratos funcionais. A suíte completa, o navegador e as rodadas de 25 salas passaram. As medições em ordem invertida ajudam a distinguir a variação da bancada de uma alteração sustentada de desempenho. Os resultados de carga prolongada e de estresse da Tarefa 07.1 continuam como referência fechada daquela etapa.
