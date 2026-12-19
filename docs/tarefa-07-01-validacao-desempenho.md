# Tarefa 07.1 · Validação complementar de desempenho e estabilidade

## 1. Resumo executivo

A meta operacional de 25 partidas simultâneas foi atingida no ensaio direto de Kestrel com WebSockets. As 75 partidas das três rodadas moderadas concluíram com p95 mediano de comando de 477 ms. A margem de 30 também concluiu as três rodadas. A rajada de 50 chegou a p95 de 1,23 s e p99 de 3,36 s, com 150 conclusões.

O teste prolongado durou 30 min 31 s, com 2.225 partidas concluídas, 60.730 comandos confirmados, 445 reconexões e zero falhas. Após a expiração, a amostra voltou a zero salas e zero trabalhos de entrega. Os resultados descrevem o ambiente e os perfis medidos. [Amostras e comparações](tarefa-07-01-benchmarks.json).

## 2. Metodologia e ambiente

- Windows 11 Pro x64, build 26300. AMD Ryzen 5 3600 com seis núcleos e 12 processadores lógicos. SDK .NET 10.0.405. Execução Release em loopback, sem debugger.
- Kestrel e clientes SignalR em processos separados. O subprocesso do servidor sobe a aplicação real, migra um SQLite sintético novo e configura somente a retenção do ensaio em oito segundos e a varredura em um segundo. O relógio normal do produto decide as transições.
- Cada partida usa dois assentos autenticados e 24 instâncias de carta. O código de medição usa duas perspectivas e valida a conservação, a visibilidade das cartas ocultas, a ordenação do log e as revisões. Os perfis leve, moderado e de rajada usam respectivamente 800, 300 e zero ms depois das primeiras oito ações de cada jogador. O restante do roteiro exerce movimento, virada, posição, autorização, visualização e encerramento. As séries de 25 e 30 no perfil moderado reconectam um assento a cada cinco salas. O prazo do cliente de benchmark para execução ou espera da projeção é de 20 s.
- As latências separam ack de comando, atualização recebida, sincronização explícita e retomada. Medem-se p95 a partir de 20 amostras e p99 a partir de 100, pelo posto mais próximo. As tabelas usam a mediana das três repetições. O throughput divide comandos confirmados pela duração ativa, excluindo preparação e descarte.
- O servidor amostra CPU, working set, heap, alocação, gerações de GC, ThreadPool, ocupação dos gates e fila. O contador SQL registra somente quantidade e tempo de comandos concluídos. A classe de sessão inclui consultas que mencionam a tabela `UserSessions`. Tempos SQL sobrepostos podem somar mais que o relógio da execução.

O ensaio direto usa WebSockets como modalidade principal. LongPolling compara o efeito do transporte no mesmo host e roteiro. O Edge mede os circuitos Blazor em um host separado da rodada direta. A ferramenta de Kestrel permite escolher uma porta efêmera e o runtime fornece os contadores usados no processo. [Kestrel com WebApplicationFactory](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.mvc.testing.webapplicationfactory-1.usekestrel?view=aspnetcore-10.0) · [Contadores do runtime .NET](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/available-counters).

## 3. Gargalos confirmados

Entre 25 salas moderadas e 50 em rajada, o tempo mediano de CPU do servidor durante o exercício passou de 69,3 para 142,3 s de núcleo. O pico amostrado de trabalho pendente no ThreadPool passou de 77 para 171 itens. O p95 de entrega subiu de 455 para 1.555 ms. O cliente de carga consumiu menos de 1,3 s de CPU por repetição nesses dois níveis. O trabalho do servidor cresce mais que o do gerador.

Em 25 salas, aproximadamente 4,3 mil dos 5,3 mil comandos SQL da janela ativa tocaram `UserSessions`. O tempo acumulado dessa classe foi de aproximadamente 66,7 dos 91,1 s medidos no SQL. Em 50 salas, foram cerca de 8,2 mil dos 10,1 mil comandos e 168,9 dos 245,5 s de SQL. A revisão de sessão tem participação alta no custo observado. O somatório inclui comandos concorrentes e não representa uma parcela direta da latência de um comando.

O maior número observado de projeções aguardando por conexão foi um em todos os níveis. Na rajada de 50, houve até 33 gates ocupados na mesma amostra. Isso mede ocupação, sem separar o tempo de espera do trabalho sob o gate. Os resultados não atribuem a demora a uma fila sem limite, nem a um tempo específico de serialização.

## 4. Correções realizadas

A bancada foi ampliada para separar processos, exercitar WebSockets de verdade e discriminar timeouts de ack de timeouts na espera do snapshot. O teste inclui um limitador TCP e recuperação após interrupção. A política de cadastro e login, o modelo SQLite e o runtime de duelo são os da revisão de referência desta tarefa.

## 5. Comparações antes e depois

A Tarefa 07 registrou 1.466 ms de p95 de comando na rajada de 50 salas, sem falhas em três repetições. Em 100 salas, registrou p95 mediano de 2.672 ms e 15, 14 e 21 salas com falha. O TestServer da rodada anterior executava clientes e aplicação no mesmo processo. A comparação controlada desta tarefa troca apenas o transporte entre os perfis de rajada de 25 salas do Kestrel. [Resultados da Tarefa 07](tarefa-07-benchmarks.json).

| Rajada de 25 salas | LongPolling | WebSockets | Variação da mediana |
| --- | ---: | ---: | ---: |
| p95 de comando | 838 ms | 602 ms | −28% |
| p99 de comando | 2.968 ms | 1.571 ms | −47% |
| p95 de entrega | 1.295 ms | 714 ms | −45% |
| Throughput | 50,6 comandos/s | 83,1 comandos/s | +64% |
| Statements SQL | 7.983 | 5.063 | −37% |
| CPU acumulada do servidor | 93,0 s | 57,9 s | −38% |
| Alocação do servidor | 626 MB | 381 MB | −39% |

As três repetições de cada transporte completaram 75/75 salas. O p95 de comando separou as faixas. O p99 teve sobreposição entre 1.607 e 1.922 ms e é um indício menos estável. A troca de transporte na bancada explica diferenças mensuráveis nesta comparação. Os timeouts históricos de 100 salas não reapareceram no intervalo até 50 hoje exercitado. A contribuição de cada camada para aqueles timeouts específicos permanece indeterminada.

Na mesma comparação, os statements que mencionam a tabela de sessões passaram de 7.008 para 4.108. O endpoint do GameHub aplica a política bearer às requisições HTTP do transporte. O LongPolling passa repetidamente por esse caminho, e as verificações dentro dos comandos continuam sendo exercitadas nas duas modalidades. [Política do GameHub](../YuGiOh-Unrestricted/Security/AuthenticationSetup.cs) · [Mapeamento do endpoint](../YuGiOh-Unrestricted/Program.cs).

## 6. Resultados por quantidade de partidas

| Salas / conexões | Perfil | Salas concluídas | Mediana (ms) | p95 (ms) | p99 (ms) | Comandos/s |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 1 / 2 | Moderado | 3/3 | 11 | 171 | — | 6,8 |
| 5 / 10 | Moderado | 15/15 | 11 | 174 | 331 | 28,3 |
| 10 / 20 | Moderado | 30/30 | 22 | 198 | 329 | 55,5 |
| 20 / 40 | Moderado | 60/60 | 267 | 369 | 472 | 62,8 |
| 25 / 50 | Moderado | 75/75 | 262 | 477 | 940 | 65,6 |
| 30 / 60 | Moderado | 90/90 | 392 | 535 | 755 | 67,9 |
| 50 / 100 | Rajada | 150/150 | 697 | 1.230 | 3.360 | 80,0 |

Em 25 salas, os três p95 de comando ficaram entre 454 e 525 ms. As quinze retomadas desse nível passaram, com mediana por repetição de aproximadamente 343 ms. Em 30 salas, o p95 de entrega subiu de 455 para 569 ms. Em 50, a cauda p99 de mais de três segundos caracteriza degradação sob rajada, ainda com 150 conclusões e conservação verificada. Os 20 segundos de prazo do cliente permaneceram iguais aos do benchmark da Tarefa 07.

No perfil leve de cinco salas, as 15 partidas concluíram. A mediana de comando ficou em 12 ms, com p95 de 326 ms e 15,4 comandos/s, incluindo as pausas de 800 ms.

## 7. Consumo de recursos por cenário

Os valores em MB usam base decimal. A CPU acumulada em segundos de núcleo e a alocação cobrem a janela ativa. O working set e o heap do servidor são picos amostrados por repetição. O JSON fornece as três amostras completas, inclusive as coletas por geração e os recursos do cliente.

| Salas / perfil | CPU servidor / cliente (s) | Working set servidor (MB) | Heap servidor (MB) | Alocação servidor / cliente (MB) | SQL / SQL de sessão |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 moderado | 1,1 / 0,1 | 156 | 16 | 15 / 3 | 201 / 163 |
| 5 moderado | 3,3 / 0,3 | 164 | 17 | 78 / 20 | 1.044 / 853 |
| 10 moderado | 12,7 / 0,3 | 178 | 21 | 156 / 39 | 2.081 / 1.696 |
| 20 moderado | 55,2 / 0,6 | 175 | 24 | 314 / 70 | 4.169 / 3.399 |
| 25 moderado | 69,3 / 0,8 | 183 | 27 | 398 / 89 | 5.286 / 4.311 |
| 30 moderado | 89,2 / 0,9 | 185 | 29 | 482 / 105 | 6.405 / 5.229 |
| 50 rajada | 142,3 / 1,2 | 190 | 30 | 759 / 159 | 10.085 / 8.185 |

O servidor fez 49 coletas Gen0 na mediana de 25 salas e 94 em 50. Os pushes recebidos pelos clientes foram de 12,6 MB de JSON em 25 salas moderadas e 22,3 MB em 50 em rajada. As médias de uso de CPU equivalem a cerca de 7,0 e 8,8 processadores lógicos durante essas janelas, respectivamente.

## 8. Resultados dos testes prolongados

O ensaio teve 89 ciclos de 25 partidas, com pausas de 2,2 s entre ciclos e cinco reconexões em cada um. Os ciclos com histórico adicional chegaram a 189 eventos em uma partida. As 2.225 partidas concluíram e as 445 reconexões passaram. Foram 60.730 comandos confirmados. O p95 mediano por ciclo foi de 551 ms para comandos e 564 ms para entrega, com pior p95 de comando de 980 ms. Na janela ativa acumulada de 1.108 s, o servidor usou 7.163 s de CPU e o cliente usou 66,6 s.

| Janela pelo início do ciclo | Partidas concluídas | p95 mediano de comando (ms) | Pico de working set (MB) | Pico de heap (MB) |
| --- | ---: | ---: | ---: | ---: |
| 0–5 min | 425 | 459 | 193,7 | 31,7 |
| 5–10 min | 375 | 492 | 193,1 | 32,7 |
| 10–15 min | 375 | 545 | 193,9 | 34,0 |
| 15–20 min | 350 | 557 | 197,9 | 28,6 |
| 20–25 min | 350 | 635 | 200,1 | 32,7 |
| 25–30 min | 350 | 624 | 209,4 | 31,1 |

Antes da carga, o working set era de 116,8 MB e o heap gerenciado de 12,5 MB. Ao terminar os comandos e desconectar os clientes, o servidor retinha 25 salas aguardando expiração e zero trabalhos de entrega. Após a expiração, os dois contadores chegaram a zero. Dez segundos depois, o working set ficou em 199,9 MB e o heap em 17,7 MB. Durante as transições houve até 50 salas no dicionário, incluindo o ciclo anterior em retenção, com pico de 50 conexões de duelo e uma projeção aguardando por conexão.

O working set cresceu durante a rodada e não retornou ao nível inicial na estabilização curta. O heap gerenciado permaneceu entre 9,6 e 25,4 MB nas amostras de fim de ciclo, e as estruturas do runtime foram liberadas. A latência aumentou nas janelas finais. Essas evidências descrevem o processo e o intervalo observados, sem identificar a causa do aumento tardio nem excluir crescimento em períodos mais longos.

## 9. Resultados com conexões lentas

O proxy local limita um fluxo TCP do servidor para um único destinatário. Depois que a partida começa, o proxy entrega até 1.024 bytes por intervalo de 250 ms e lê o próximo bloco somente depois da entrega anterior. O adversário executa compras e 180 sorteios enquanto outras salas jogam. Depois do corte do socket, o destinatário usa a ligação direta para recuperar a revisão e o histórico público. Os contadores do proxy distinguem bytes lidos do servidor de bytes efetivamente encaminhados.

Em três repetições de cinco salas, a janela de limitação durou 8,55 a 9,85 s e encaminhou 33.792 a 38.912 bytes. O p95 dos comandos do adversário rápido ficou entre 172 e 179 ms, e o p95 nas outras salas ficou entre 68 e 175 ms. Os 15 duelos concluíram. Cada destinatário limitado recuperou o log contínuo e a revisão atual em 13,6 a 15,2 ms após o corte, enquanto o proxy foi retirado da rota. As verificações de visibilidade e ordenação passaram. O limite observado continuou em uma projeção aguardando por conexão.

## 10. Capacidade operacional observada

A meta de 25 partidas foi atingida no perfil moderado com clientes diretos, incluindo reconexões. O p95 observado é compatível com o uso interativo do grupo testado, com cauda próxima de um segundo em algumas rodadas. A margem de 30 partidas também completou as três rodadas e mostrou aumento de ocupação e latência. Em 50 salas, a rajada elevou a cauda para mais de três segundos e concluiu toda a carga. Os resultados de Kestrel em loopback e os de navegador permanecem identificados por modalidade.

## 11. Limitações conhecidas

- Os clientes diretos exercitam o GameHub sobre Kestrel, com dois circuitos Blazor reais no ensaio separado. A capacidade dos clientes diretos não representa a capacidade com a mesma quantidade de navegadores.
- A CPU, o heap e as alocações do host e do gerador de carga são separados por processo, mas ambos usam a mesma máquina. O Edge informa contadores do motor no contexto do ensaio de render.
- Os picos de fila, gates e ThreadPool são amostrados a cada 600 ms. Não há duração individual da espera em cada gate nem atribuição exata de CPU entre EF, serializador, ThreadPool e runtime. O roteador soma os bytes recebidos no ensaio lento. Nos WebSockets diretos, o volume representa o payload dos pushes recebidos, excluindo framing e sincronizações completas.
- A estabilidade é observada no intervalo e nos ciclos executados. A limpeza do runtime e o retorno do heap são critérios distintos.

## 12. Testes automatizados e validação no navegador

O restore e os builds Debug e Release da solução, além do build Release do harness, passaram. Os builds registraram zero avisos e zero erros. Foram 134 testes aprovados em Debug e 134 em Release, sem falhas ou skips. Cada execução inclui as três sequências de 360 passos de invariantes. A auditoria NuGet de dependências diretas e transitivas abrangeu cinco projetos da solução e o projeto de benchmark, com zero vulnerabilidades reportadas. Os bancos dos dois ensaios diretos passaram nas verificações de integridade e chaves estrangeiras.

O Edge 159.0.4402.55 passou nos 19 cenários com Kestrel nativo e dois jogadores em contextos independentes. A validação incluiu cadastro, login, importação autorizada, navegação no catálogo, decks, permissões, log extenso, interrupção real do WebSocket, troca de aba, expiração e encerramento. O banco desse ensaio passou em `integrity_check` e `foreign_key_check`. As sete migrations estavam aplicadas no banco temporário e o EF Core confirmou conformidade do modelo com o snapshot.

As 120 ações de moeda chegaram ao log com mediana de 15,6 ms, p95 de 22,8 ms e p99 de 30,1 ms. Os 160 eventos continuaram disponíveis, com 50 elementos de log no DOM. Os dois circuitos registraram 802 frames WebSocket recebidos com 549.359 bytes de payload. A recuperação do navegador após religar o proxy levou 4,78 s. O JSON inclui as durações de tarefas, scripts e layout do motor do navegador. Trata-se de uma rodada de circuito completo, com timers e caminho de reconexão diferentes dos clientes diretos.

## 13. Critérios de aceitação

| Critério | Situação | Evidência |
| --- | --- | --- |
| Meta operacional de 25 salas | Atendida nos clientes diretos | Três rodadas moderadas, 75/75 conclusões, p95 de 454–525 ms e 15 retomadas. |
| Margem de 30 salas | Avaliada | Três rodadas, 90/90 conclusões e p95 mediano de 535 ms. |
| Estresse de 50 salas | Avaliado com degradação | 150/150 conclusões. Cauda p99 de 3,36 s na rajada, sem perda de conservação detectada. |
| Destinatário lento | Atendido no perfil ensaiado | Limite TCP efetivo, 15/15 conclusões, três recuperações de histórico e fila amostrada de até um snapshot por conexão. |
| Rotação prolongada e descarte | Atendido no intervalo ensaiado | 30 min 31 s, 89 ciclos sem falhas e zero salas ou trabalhos depois da expiração. |
| Validação funcional e integridade SQLite | Atendidas | 134 testes por configuração, 19 cenários no Edge, três bancos temporários íntegros, sete migrations aplicadas na validação e zero vulnerabilidades reportadas. |
| Atribuir a causa dos timeouts da Tarefa 07 | Parcial | O controle por transporte isolou diferenças no custo de SQL e CPU. O cenário histórico de 100 salas ficou fora dos níveis aprovados. |

## 14. Estado final do Git

A branch `Codex` iniciou limpa em `43fff46`. As alterações da avaliação estão na bancada, nas instruções de reprodução e nos dois entregáveis. HEAD e índice foram conferidos contra os valores iniciais. A comparação SHA-256 do banco definitivo coincidiu antes e depois da carga. Esse arquivo ficou fora dos hosts de teste e de benchmark.

`git diff --check` e a verificação de espaços dos arquivos novos passaram.

## 15. Conclusão

Os resultados sustentam o uso interativo de 25 partidas simultâneas com clientes diretos nesse ambiente. A margem de 30 preservou a conclusão da carga. A rajada de 50 mostrou cauda maior e mais trabalho pendente no servidor. WebSockets foi mais rápido que LongPolling no cenário controlado, e o teste prolongado confirmou o descarte das estruturas após o último ciclo. O aumento de latência nas janelas finais e a capacidade com muitos circuitos completos continuam como limites da avaliação.
