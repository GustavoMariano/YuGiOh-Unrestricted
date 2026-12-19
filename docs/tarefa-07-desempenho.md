# Tarefa 07 · Desempenho e recursos em processo único

## 1. Resumo executivo

As medições distinguem operações SQLite, projeção e serialização, clientes .NET SignalR sobre LongPolling, e navegação real no Edge com circuitos Blazor. Os valores descrevem somente a máquina e os perfis exercitados. Os dados sintéticos, a metodologia e as amostras individuais são reproduzíveis pelo [harness](../benchmarks/README.md) e estão no [artefato estruturado](tarefa-07-benchmarks.json).

No catálogo de 50 mil cartas, a primeira página reduziu a mediana de oito buscas amplas de 1.965 ms para 176 ms. Uma atualização de duelo com 10 mil eventos passou de 1.438.438 para 4.122 bytes de JSON no cenário isolado, com acesso ao histórico integral preservado. O importador definitivo caiu de 20.000 para 157 statements ao processar 20 mil registros. A rajada direta completou 50 salas sem falhas em ambas as versões e apresentou timeouts a partir de 100 salas.

## 2. Estado inicial

Branch `Codex` no commit `8b03321` (`Codex 06`), em alinhamento com `origin/Codex`, com checkout e índice limpos. A suíte de referência em Release passou com 113 testes, incluindo as três sementes de 360 passos de invariantes. Foram revisados os seis relatórios e os caminhos do banco, do runtime, do host e do circuito. [Auditoria original](../../YuGiOh-Unrestricted_Audit_V1/00_INDEX.md) · [Tarefa 01](tarefa-01-modernizacao.md) · [Tarefa 02](tarefa-02-autenticacao-seguranca.md) · [Tarefa 03](tarefa-03-autorizacao-permissoes-privacidade.md) · [Tarefa 04](tarefa-04-integridade-banco-dados.md) · [Tarefa 05](tarefa-05-integridade-duelos.md) · [Tarefa 06](tarefa-06-concorrencia-reconexao.md).

## 3. Ambiente de execução

AMD Ryzen 5 3600, seis núcleos e 12 processadores lógicos. Windows 11 Pro x64, build 26300, com 17.084.563.456 bytes de RAM física. SDK .NET 10.0.405, runtime .NET 10.0.16, EF Core 10.0.16 e SQLite 3.54.0. O host de benchmark roda em Release, sem debugger e com logging suprimido só na configuração do harness. O `TestServer` inclui a aplicação, o GameHub, o serializador e o provedor em um único processo que também contém os clientes do ensaio. O Edge 159.0.4402.55 usa o host Kestrel nativo em loopback e WebSockets de Blazor.

## 4. Metodologia de benchmark

- **Banco e serviços.** Aquecimento por consulta e importação preliminar. As consultas leem catálogos de 1.000, 10.000, 20.000 e 50.000 itens sintéticos, com uma carta adicional de aquecimento. Nome, tipo e combinação têm resultados reproduzíveis. Os lotes de 1.000, 10.000 e 20.000 registros têm 10% de duplicatas internas. Reimportar gera novos GUIDs e repete os mesmos IDs externos. O custo de parse do JSON é um microbenchmark separado, sem I/O de disco, e a escrita usa o serviço real.
- **Projeção e serialização.** O microbenchmark gera 100, 500, 1.000, 5.000 e 10.000 eventos públicos de formato estável. A mesa fica sem cartas para isolar a inclinação causada pelo log. A primeira projeção e a primeira serialização aquecem os respectivos caminhos. Medidas de JSON não incluem framing ou cabeçalhos de transporte.
- **Multiplayer.** A execução estabelece duas conexões autenticadas por sala, com dois decks de 12 instâncias. Compra, embaralhamento, vida, dado, moeda, movimento, virada, pedido, aceitação e fim passam pelos mesmos endpoints da aplicação. O relógio de comando mede invocação e ack. A entrega mede do envio ao primeiro snapshot que incorpora a sequência. A carga moderada pausa 100 ms depois das primeiras ações de cada jogador, e a leve pausa 600 ms. A interrupção do cliente .NET ocorre numa sala a cada cinco. Testam-se níveis de 1, 5, 10, 25, 50 e 100 salas, com parada de crescimento por erro, p95 acima de 2 s ou working set acima de 1,4 GB.
- **Tempo e alocação.** `Stopwatch`, `Process` e `GC` medem no próprio processo. `DiagnosticListener` conta comandos EF concluídos e sua duração, sem registrar parâmetros. O transporte soma corpos HTTP LongPolling e os DTOs JSON observados. A rotina e o JSON registram medianas, faixas e percentis quando há amostras suficientes. As faixas sobrepostas impedem atribuir oscilações pequenas à otimização.
- **Navegador e limpeza.** O navegador usa dois contextos independentes, SQLite recém-migrado e mil cartas para a pesquisa volumosa. O harness acompanha 120 ações consecutivas, elementos de DOM, frames WebSocket e recuperação de histórico. Em outro ensaio, o prazo sintético de retenção é reduzido para medir fases e liberação de salas. Nenhuma coleta de lixo forçada entra nas medições principais.

Os providers SQLite não executam I/O ADO.NET de forma assíncrona real. A análise se concentra no volume de trabalho, no tempo de seção crítica e nas operações evitadas. [Limitações assíncronas do Microsoft.Data.Sqlite](https://learn.microsoft.com/dotnet/standard/data/sqlite/async).

A comparação principal durou 628,5 s na referência e 588,8 s após a primeira implementação. A escrita em lotes com listas parametrizadas de valores regrediu nessa rodada. A alternativa final foi comparada em uma nova rodada isolada executando o mesmo código de medição nas duas versões, com 50 mil cartas pré-carregadas e três repetições por volume. O JSON apresenta essa rodada em `importRetest` e identifica a série completa anterior em `importRetest.fullRun`.

## 5. Baseline completo

A execução principal da referência durou 628,5 s. O primeiro `GET /login`, incluindo inicialização do TestServer e primeira renderização, foi de 692,1 ms numa amostra. Na pesquisa ampla, oito chamadas levaram respectivamente 59,2, 444,8, 777,1 e 1.964,9 ms de mediana para 1 mil, 10 mil, 20 mil e 50 mil cartas. A última série alocou 498,6 MB e retornou 50.001 registros por chamada. A consulta por ID usou a chave primária, e 25 consultas equivalentes levaram 50,0 ms no catálogo maior.

Importar 20.000 registros fez 20.000 escritas e levou 714,7 ms, com 18.000 inserções. Reimportar levou 434,3 ms, com zero novas linhas e 20.000 escritas tentadas. Os 4,24 MB de JSON sintético dessa faixa foram lidos pelo parse de referência em 6,1 ms de mediana, medição isolada da leitura efetiva do arquivo no componente.

A projeção com 10.000 eventos públicos e sem tabuleiro tinha 1.438.438 bytes. Ao projetar 200 vezes, a alocação mediana foi de 16,7 MB. Ao serializar a projeção 30 vezes, a mediana foi de 131,0 ms. A referência encerrou sem falha até 50 salas na rajada e registrou 12, 13 e 12 falhas nas três repetições de 100 salas. O p95 de invocação mediano nessa faixa foi de 3.070 ms. As demais métricas estão no artefato, incluindo alocações, SQL, percentis e corpos HTTP.

## 6. Gargalos identificados

- O custo da busca ampla crescia com a quantidade de objetos e imagens entregues à interface. A contagem SQL era a mesma em cada faixa. O provedor materializava descrições e atributos de todas as cartas encontradas, mesmo quando o usuário queria apenas percorrer a lista.
- O `ON CONFLICT` da Tarefa 04 já eliminava consultas individuais e protegia a unicidade. A escrita ainda executava um statement por cartão, inclusive na reimportação sem alterações.
- Cada snapshot copiava o log inteiro, inclusive enquanto a única alteração era de presença, uma ação simples ou um novo registro. A serialização voltava a enviar todos os eventos a ambos os jogadores.
- A listagem de decks carregava toda a navegação de composição e catálogo para então renderizar nome e contagem. A leitura da composição para editar e selecionar deck já era filtrada por proprietário e precisava das referências ao catálogo.
- Dentro do gate, `Execute` e `RequestSync` consultavam a mesma sessão antes da validação de ambos os assentos. As verificações de sessão na saída, no hub e do solicitante de uma autorização continuam sendo pontos de segurança distintos.

## 7. Consultas e índices SQLite

`EXPLAIN QUERY PLAN` encontrou `SCAN Cards` e uma ordenação temporária nas consultas representativas ampla e combinada. O harness usa a mesma forma paginada de diagnóstico nas duas bases para comparar índices. O filtro por trecho usa `instr`. O lookup interno usa `sqlite_autoindex_Cards_1`, e a busca positiva pelo ID externo usa `IX_Cards_CardId`. A listagem utiliza `IX_Decks_UserId`, a composição usa o índice composto que começa por `DeckId` e o roster usa `IX_Matches_Code` e `IX_MatchPlayers_MatchId_Seat`. Sessões usam sua PK e o vínculo de usuário, e o nickname tem índice único.

As mudanças mantêm a consulta de substring. A página reduz materialização e renderização, com ordenação estável por nome e ID. Acrescentar índices genéricos seria um custo de armazenamento e escrita sem demonstrar benefício adicional para o conjunto de filtros. Nenhuma migration foi necessária. O índice existente do proprietário continua atendendo listagens de até três decks por conta. As transações de edição e importação continuam preservando as constraints.

## 8. Autenticação e validação de sessões

Com uma associação já estabelecida, o runtime verifica o vínculo, revalida a sessão do outro participante e valida a do ator sob o gate, depois do carregamento do deck quando aplicável. A verificação repetida do próprio ator foi consolidada. A entrada continua usando autenticação do hub e conferência do roster. A entrega valida a sessão do destinatário imediatamente antes de enviar. A revogação, a expiração, as permissões e as checagens de operador e antiforgery foram preservadas. Nenhum cache de sessão foi criado e o hashing de senhas permanece igual.

Na rajada de 50 salas, a mediana do total SQL da preparação, exercício e descarte caiu de 21.492 para 19.573 statements. Este total inclui comandos de tabuleiro, autenticação, revalidações, sincronizações e varreduras. O perfil com interrupções tem resultados de reconnect separados, sem atribuir o tempo de espera inteiro à autenticação.

## 9. Catálogo e pesquisa

`SearchPageAsync` pede 51 linhas para determinar se existe próxima página e renderiza até 50. A projeção lista ID, nome e miniatura. O popup consulta a carta completa sob demanda. Nome, tipo e resultados continuam navegáveis, incluindo empates de nome ordenados por ID. A interface mantém os filtros e o número da página ao abrir e fechar detalhes. A solicitação de página anterior é cancelada quando a atual a substitui. A tabela de desempenho compara a primeira interação, pois a referência materializava todos os resultados nesse ponto.

## 10. Importação

O serviço envia lotes de até 128 linhas em um único parâmetro JSON, lido pelo `json_each` do SQLite em ordem de arquivo. Todos os lotes de um arquivo pertencem à mesma transação. Uma violação depois do primeiro lote reverte o arquivo inteiro. O primeiro registro de cada ID é mantido, inclusive entre dois lotes. O teste confirma que GUIDs, números, nulos, textos Unicode e caracteres de controle continuam acessíveis após gravar. O operador, o limite binário do arquivo, a desserialização da página e o feedback de importados e ignorados preservam as mesmas regras.

Para 20 mil entradas, o ensaio isolado mediu 1.032 → 786 ms de mediana na importação, com uma pequena sobreposição das faixas. O throughput calculado pela mediana foi de 19,4 → 25,4 mil entradas/s, com 18 mil inserções nas duas versões. Na reimportação, 577 → 290 ms sem sobreposição, com zero inserções. A alocação na importação caiu de 152,5 MB para 19,5 MB. A serialização interna do parâmetro já está incluída no custo de escrita do serviço. O parse da carga de entrada é uma medição separada.

## 11. Carregamento de decks

As páginas `Decks` e `Battle` pedem ID, nome e a soma `Int64` no SQLite. Continuam válidas contagens zero e contagens legadas maiores que `Int32`. A consulta de edição e a seleção completa preservam as políticas anteriores, inclusive a expansão máxima e a composição congelada. O benchmark mede listagem separadamente de um ciclo de leitura, seleção, adição, remoção e nome. O custo de expandir 24 instâncias por sala participa da preparação no cenário multiplayer, sem ser atribuído à listagem.

## 12. Projeções e comunicação SignalR

`UpdateMatch` envia as zonas autorizadas da revisão e até 24 eventos recentes. O DTO informa o último número do log no servidor. Entrada e retomada entregam o histórico completo na primeira projeção confirmada. A página usa essa resposta e elimina o `RequestSync` redundante do fluxo interativo. O comando explícito de sincronização continua disponível. A captura, o cancelamento da geração anterior e a fila de uma projeção aguardando envio da Tarefa 06 continuam valendo. IDs internos e detalhes das cartas adversárias ocultas permanecem ausentes.

O tamanho JSON de um snapshot é uma medida do DTO. Os bytes LongPolling incluem protocolo e respostas HTTP sem cabeçalhos, e os frames vistos no Edge medem o circuito Blazor. Os três números não são equivalentes. A alocação em bytes também inclui objetos, serialização e instrumentação, e foi analisada separadamente.

Na rajada de 50 salas, com histórico curto, foram cerca de 1.750 mensagens observadas. Os corpos das respostas HTTP totalizaram 24,65 → 24,74 MB por repetição, cerca de 0,49 MB por sala quando se divide o total pelas 50 salas. O JSON somado dos pushes ficou em 19,46 → 19,55 MB. As faixas de mensagens e volume se sobrepõem. A economia do log aparece na atualização com histórico longo.

## 13. Crescimento do log

O servidor preserva o log integral em memória. O cliente mantém o maior número contíguo já aplicado. Se chegar uma cauda após um salto, solicita eventos posteriores ao cursor em páginas de até 256 pelo próprio vínculo autorizado. Repetições são ignoradas e uma lacuna não avança o cursor. Nova geração ou sala começa a partir da sincronização autorizada, e respostas antigas não alteram o buffer. O servidor não presume entrega ou confirmação ao substituir um snapshot na fila.

O painel Blazor renderiza até 50 itens por vez, com acesso a páginas antigas e retorno à mais recente. O tamanho do DOM fica limitado independentemente dos eventos retidos. Não se perdeu nenhum evento do ciclo da partida e o log continua disponível na reconexão.

## 14. Consumo de memória por partida

O perfil de fases observa cinco salas e dez conexões, primeiro selecionando decks, depois iniciando, ficando ociosas, acumulando 500 eventos numa delas, encerrando, desconectando e expirando. Mantém medidas distintas de bytes vivos estimados no heap gerenciado, working set e bytes alocados nas operações. A amostra de referência após expirar registrou zero salas e zero trabalhos de envio, com working set de 163,6 MB. O processo inclui infraestrutura persistente do host, caches, clientes e heap já reservado. A diferença de working set entre fases permite descrever um custo aproximado no ensaio, sem isolar a parcela exata de cartas, pedidos ou tarefas.

Após preparar cinco salas, o working set foi de 106,7 para 142,8 MB na versão atual, diferença de 36,2 MB ou aproximadamente 7,2 MB por sala incluindo os dez clientes e o aquecimento. Após 500 eventos, a campanha de cinco salas observou 160,8 MB de working set e 12,1 MB de heap gerenciado. Após encerrar e expirar, o runtime retornou a zero salas e zero trabalhos com 165,8 MB de working set e 21,0 MB de heap. O estado retido do processo e o momento das coletas variam entre fases.

## 15. Alocações e garbage collector

As medidas usam `GC.GetTotalAllocatedBytes` e as contagens das três gerações. Batches com os mesmos parâmetros sintéticos medem escrita, enquanto as séries de projeção e serialização isolam o crescimento do log. Não foram introduzidos pools complexos, objetos de cartas compartilhados entre usuários, nem estruturas mutáveis entre salas. Templates de SQL são strings imutáveis. O buffer de histórico de cada página continua separado do estado e da fila de entrega do servidor.

A rajada de 50 salas alocou 1,97 → 1,83 GB ao longo da execução e teve 255 → 235 coletas de geração 0. As gerações 1 e 2 têm faixas sobrepostas. O volume alocado ao longo da janela é uma métrica diferente do heap residente medido ao final. A CPU acumulada foi de 258,1 → 232,1 segundos de processador.

## 16. Renderização Blazor

A busca rende até 50 cartões de catálogo e a imagem que cada um já usava. A renderização do log usa uma janela de 50 elementos e pula atualizações quando a contagem e a página permanecem iguais. Optou-se por páginas porque as mensagens têm alturas variadas e a leitura de eventos anteriores precisa de posições estáveis. O benchmark de Edge mede DOM, latência até o evento aparecer, tarefas do motor do navegador e frames WebSocket. [Virtualização de componentes Razor](https://learn.microsoft.com/en-us/aspnet/core/blazor/components/virtualization?view=aspnetcore-10.0).

## 17. Serviços em segundo plano

O ensaio `phases/idleSweep` manteve cinco salas e dez jogadores conectados sem comandos durante cerca de três segundos. A configuração acelerada de teste roda a limpeza a cada segundo, ainda com verificação de sessão e sala. O intervalo capturou 35 → 33 statements e 2,38 → 2,33 segundos de CPU em uma amostra por versão. Os ensaios de fases e rotação confirmam remoção de runtime e entrega no prazo sintético configurado. Nenhum intervalo de produção foi alterado.

## 18. Resultados dos testes de carga

Cada repetição abre duas conexões autenticadas por sala. O tempo de preparação inclui login, criação, entrada, seleção e sincronização. A taxa de comandos usa apenas a janela de exercício. Em uma sala sem interrupções, cada jogador executa dez comandos de tabuleiro. Os jogadores também exercitam solicitação, aprovação, encerramento de visualização e encerramento do duelo, com 24 comandos aceitos por sala completa. O ensaio confere conservação de 24 instâncias, finalização e encerramento de visualizações.

| Salas / conexões | p95 comando (ms) | Comandos/s | Exercícios com falha em cada rodada |
| --- | ---: | ---: | --- |
| 1 / 2 | 177 → 160 | 21,2 → 22,3 | 0, 0, 0 → 0, 0, 0 |
| 5 / 10 | 331 → 289 | 41,4 → 49,9 | 0, 0, 0 → 0, 0, 0 |
| 10 / 20 | 455 → 395 | 42,8 → 47,1 | 0, 0, 0 → 0, 0, 0 |
| 25 / 50 | 1.048 → 786 | 47,2 → 51,6 | 0, 0, 0 → 0, 0, 0 |
| 50 / 100 | 1.613 → 1.466 | 47,5 → 49,6 | 0, 0, 0 → 0, 0, 0 |
| 100 / 200 | 3.070 → 2.672 | 45,7 → 50,2 | 12, 13, 12 → 15, 14, 21 |

No nível de 50 salas, o p95 de entrega caiu de 2.296 para 1.807 ms. O p95 de comando e o p99, de 11.387 → 11.752 ms, tiveram faixas sobrepostas. Na carga moderada de cinco salas, foram 38,3 → 38,7 comandos/s, sem falhas e com faixas sobrepostas. Com uma interrupção em cinco salas, foram 38,0 → 43,8 comandos/s sem falhas, também com faixas sobrepostas. A carga leve de uma sala caiu de 3,6 para 3,0 comandos/s. O SQL por repetição caiu em todos esses perfis. Recusa e validação de janelas sob interrupção foram exercitadas no navegador e nos testes funcionais.

## 19. Resultados dos testes prolongados

O teste de rotação executou oito ciclos de cinco salas, com uma interrupção por ciclo e pausas para expiração. Foram 952 comandos aceitos em cada uma das duas execuções, sem falhas. Depois do último ciclo houve mais um período de estabilização. As execuções duraram 66,9 → 65,4 s. Ao final, as duas registraram zero salas e zero trabalhos de entrega. Durante os ciclos, o working set variou de 203,1 a 217,4 MB na referência e de 216,9 a 224,6 MB depois. Nas últimas amostras de estabilização ficaram 210,6 → 222,0 MB de working set e 26,8 → 23,0 MB de heap.

O intervalo observa descarte e retenção de curto prazo. O perfil de fases durou 27,2 → 45,3 s. Na fase de 500 novos eventos, houve menos bytes alocados, de 641,5 para 477,1 MB, enquanto o relógio de parede subiu de 16,9 para 34,3 s, com CPU de 12,4 → 12,2 s. Cada fase tem uma única amostra e a diferença temporal não é atribuída à alteração. Um perfil de horas ou dias seria necessário para detectar tendências lentas.

## 20. Capacidade observada no ambiente

O perfil de rajada progressiva usa dois clientes SignalR diretos por sala. A carga de navegador envolve dois circuitos de combate, com outros contextos temporários para confirmar isolamento e troca de abas. O primeiro cenário inclui SQL e CPU dos clientes no próprio processo, e o segundo cobre Kestrel, navegador, circuitos e reconexão por WebSocket.

50 salas e 100 conexões foi o último nível direto estável pelos critérios do harness. A mediana atual foi de 49,6 comandos/s e zero falhas, com 239,4 MB de working set medido ao final e aproximadamente seis núcleos lógicos equivalentes durante preparação e atividade. A faixa de 100 salas ultrapassou o limite de 2 s de p95 e a proporção de salas com timeout aumentou de 12%, 13% e 12% para 15%, 14% e 21%. O incremento de throughput em saturação coexistiu com mais salas incompletas.

## 21. Limitações de escalabilidade

- O runtime e o histórico sobrevivem enquanto a partida estiver retida no processo. A janela de entrega é limitada. A memória do histórico e o tamanho da primeira sincronização ainda crescem com os eventos retidos.
- As contagens de salas e trabalhos são pontos de observação. O harness não oferece um perfil de heap por objeto, máximo contínuo de working set, decomposição de CPU por chamada ou contagem exata dos snapshots substituídos. O teste determinístico de entrega bloqueada cobre fila, cancelamento, isolamento e avanço de outra sala.
- Nos testes diretos, SQLite e clientes compartilham CPU. O perfil longo do Edge é uma amostra com dois jogadores e 120 ações. As imagens externas são bloqueadas no ensaio, e o catálogo usa miniaturas vazias. Não há extrapolação para redes remotas, imagens reais ou capacidade de produção.
- A camada de importação conta o tempo do parse isolado e o da escrita. O navegador valida o fluxo de arquivo e o feedback em pequena escala. O custo de I/O e de upload de um arquivo de 20.000 registros não foi isolado.

## 22. Comparação antes e depois

As diferenças abaixo usam as medianas das séries correspondentes. CPU e alocações incluem instrumentação e custo do processo. Os resultados individuais, intervalos e unidades ficam no artefato JSON.

| Caminho | Medição | Referência → atual | Diferença |
| --- | --- | ---: | ---: |
| Busca ampla 50 mil, oito chamadas | Tempo | 1.964,9 → 176,5 ms | −1.788,4 ms (−91,0%) |
| Busca ampla 50 mil | CPU | 2.015,6 → 218,8 ms | −1.796,9 ms (−89,1%) |
| Busca ampla 50 mil | Alocação | 498,56 → 0,75 MB | −497,81 MB (−99,8%) |
| Importação final 20 mil | Tempo | 1.032,0 → 786,3 ms | −245,7 ms (−23,8%)* |
| Importação final 20 mil | CPU | 1.062,5 → 718,8 ms | −343,8 ms (−32,4%)* |
| Importação final 20 mil | Alocação | 152,54 → 19,48 MB | −133,06 MB (−87,2%) |
| Importação final 20 mil | Statements | 20.000 → 157 | −19.843 (−99,2%) |
| Reimportação final 20 mil | Tempo | 576,9 → 290,3 ms | −286,6 ms (−49,7%) |
| 30 listagens de deck | Alocação | 3,18 → 2,07 MB | −1,12 MB (−35,1%) |
| 30 listagens de deck | Tempo | 70,2 → 67,6 ms | −2,6 ms (−3,6%)* |
| 200 projeções, 10 mil eventos | Alocação | 16,73 → 0,77 MB | −15,96 MB (−95,4%) |
| 30 serializações, 10 mil eventos | Tempo | 131,0 → 0,6 ms | −130,5 ms (−99,6%) |
| Uma projeção, 10 mil eventos | JSON | 1.438.438 → 4.122 B | −1.434.316 B (−99,7%) |
| Rajada, 50 salas | SQL total | 21.492 → 19.573 | −1.919 (−8,9%) |
| Rajada, 50 salas | Tempo de CPU acumulado | 258,1 → 232,1 s | −26,0 s (−10,1%) |

\* Faixas observadas sobrepostas. Para a CPU da importação, quando a medição se aproxima da granularidade dos contadores, use as amostras do JSON. O intervalo da primeira renderização a frio foi de 692 → 922 ms em amostra única. As 25 consultas por ID no catálogo maior mediram 50,0 → 58,5 ms, com a mesma contagem SQL e alocação equivalente. A consulta em si não mudou. A carga leve, o p99 de rajada e o número de timeouts a 100 salas mostram que os ganhos dos caminhos otimizados não se reproduzem em toda métrica.

## 23. Otimizações descartadas e justificativas

- **FTS ou índice adicional no catálogo.** A busca por trecho e a ordenação de dados sintéticos continuam fazendo o trabalho SQL observado. A redução comprovável vem do limite e do formato do resultado. FTS mudaria semântica e armazenamento.
- **Leitura incremental da importação.** A escrita era o custo dominante medido. O ganho de memória durante o parse completo não foi medido de forma que justificasse substituir o caminho de arquivo.
- **Listas SQL com 64 linhas e 576 parâmetros.** A primeira implementação reduziu as escritas a 313, mas a mediana da importação de 20 mil aumentou de 715 para 1.118 ms e o tempo de CPU de 672 para 1.078 ms. A alternativa de parâmetro JSON único por lote foi validada com uma comparação isolada.
- **Cache de sessão ou de projeções privadas.** A sessão do ator e a do destinatário precisam de validação atual. O log usa números monotônicos e o snapshot continua sendo específico por destinatário.
- **Pooling de projeções e alterações no sweep.** O limite estrutural reduz as principais cópias da atualização. O custo de manutenção do pooling e a exposição de referências mutáveis não se justificaram. O sweep preserva o ritmo configurado de revogação.
- **Delta para todas as zonas.** A revisão da Tarefa 06 ainda acompanha um tabuleiro coerente e autorizado. Limitar o custo do log resolve a parte que crescia com o tempo sem introduzir versionamento separado de cada zona.

## 24. Testes anteriores e novos

113 testes da referência passaram em Release. A solução passou com 118 testes em Debug e 118 em Release, sem falhas ou skips, incluindo três seeds fixas de 360 passos de invariantes por execução. Os novos testes cobrem paginação estável e filtros, reversão de uma falha em lote tardio, duplicatas entre lotes, listagem com isolamento e soma compatível com registros legados, recuperação de lacuna com reconexão e autorização, e tamanho de cauda e paginação do log.

Os testes anteriores cobrem idempotência, concorrência, bloqueio de entrega, independência de salas, descarte, revogação, privacidade de visualizações, reconexão e conservação. Duração e percentis ficam nos benchmarks separados, sem thresholds de tempo da estação nos testes funcionais novos.

## 25. Builds e auditoria NuGet

Restore, builds Debug e Release, testes de ambas as configurações e build Release do projeto de benchmark foram executados. A referência e os builds finais da solução tiveram zero warnings e zero erros.

A auditoria NuGet com dependências diretas e transitivas reportou zero vulnerabilidades nos cinco projetos da solução e no projeto de benchmarks. O EF Core não encontrou alterações desde a última migration. Os bancos descartáveis dos benchmarks passaram `PRAGMA integrity_check` e `foreign_key_check`.

## 26. Validação no navegador

As verificações usam um banco temporário migrado por execução. O Edge acompanha ambos os assentos e administra um contexto independente para um terceiro usuário. O runner valida cadastro, login, operador e reimportação, decks, busca, partida, movimento e compra, permissões, visualizações, sorteio, histórico, reload, corte real de WebSocket, substituição de aba, revogação e expiração. O login também recebe uma verificação em viewport móvel.

Os 19 cenários passaram tanto na referência compilada a partir de `8b03321` quanto na versão final. Ambos os bancos receberam as sete migrations, passaram no `integrity_check` e tiveram zero violações em `foreign_key_check`. A versão final também foi examinada em capturas do tabuleiro e de login móvel.

| Medida em um ensaio por versão | Referência → atual |
| --- | ---: |
| Resultados renderizados na pesquisa de mil cartas | 1.000 → 50 |
| Tempo até a primeira página da busca | 368,9 → 56,0 ms |
| Itens no DOM do log após 120 ações | 160 → 50 |
| Eventos acessíveis após 120 ações | 160 → 160 |
| Ação até aparecer no próprio log, mediana / p95 | 15,9 / 23,3 → 16,3 / 22,0 ms |
| Frames WebSocket recebidos nos dois contextos durante as 120 ações | 1.015 → 792 |
| Payload desses frames | 551.260 → 548.662 bytes |
| Retomada após restabelecimento do proxy | 4.784 → 4.763 ms |

O catálogo foi percorrido até a segunda página, abriu detalhes de uma carta e retornou à primeira página. No duelo, ambos os assentos receberam os 120 eventos novos. As páginas anteriores preservaram a ordenação e o histórico permaneceu disponível após reload simultâneo, troca de aba e interrupção real. Tempos de circuito e de recuperação têm uma execução por versão. A redução de itens do DOM é estrutural, enquanto a latência de atualização e o volume de frames tiveram diferenças pequenas nesse perfil.

## 27. Arquivos criados e modificados

| Área | Arquivos |
| --- | --- |
| Banco | `CardService.cs`, `ICardService.cs`, `DeckService.cs`, `IDeckService.cs` |
| Runtime e protocolo | `DuelProtocol.cs`, `GameHub.cs`, `DuelState.cs`, `MatchRuntime.cs` |
| Blazor | `DeckBuilder.razor`, `Decks.razor`, `Battle.razor`, `Battle.razor.cs`, `DuelLog.razor`, novo `DuelLogBuffer.cs` |
| Testes | `DuelStateTests.cs` e novo `PerformanceContractTests.cs` |
| Reprodução | `benchmarks/README.md`, projeto `YuGiOh-Unrestricted.Benchmarks`, `compare.mjs` e scripts em `benchmarks/browser` |
| Relatórios | `docs/tarefa-07-desempenho.md`, `docs/tarefa-07-benchmarks.json` |

## 28. Matriz de resolução da auditoria original

| Problema | Situação | Evidência |
| --- | --- | --- |
| I11 · Partidas em memória sem remoção ou coordenação | PARCIALMENTE RESOLVIDO | Expiração e descarte da Tarefa 06 confirmados em ciclos de carga. O runtime permanece local ao processo por escopo do produto. |
| I15 · Importação por carta e materialização do arquivo | PARCIALMENTE RESOLVIDO | Escrita SQL agrupada e rollback integral verificado. O arquivo e os DTOs ainda são materializados até o limite de upload. |
| I21 · Pesquisa e renderização sem limite | RESOLVIDO | A página usa projeção de 51 linhas, mostra até 50 resultados e oferece acesso às próximas páginas. O filtro de trecho pode varrer o catálogo. |
| I22 · Broadcast integral e cópias redundantes | PARCIALMENTE RESOLVIDO | Projeções por destinatário, fila limitada e log incremental comprovados. O tabuleiro autorizado é reenviado, e a entrada ou retomada usa o histórico completo. |
| I24 · Ausência de suíte automatizada | RESOLVIDO | 118 testes executáveis pela solução, incluindo os testes novos e 1.080 verificações de passos a cada execução. |
| I29 · Contexto EF acompanha o circuito | RESOLVIDO | Os serviços usam contextos curtos criados por operação. O teste com falha após o primeiro lote confirma rollback e retry sem efeitos pendentes. |

## 29. Problemas remanescentes

- A busca por trecho mantém custo de ordenação e filtragem do SQLite. Páginas muito profundas ainda usam offset.
- Histórico e projeção inicial mantêm custo proporcional ao número de eventos da sala retida. O painel limita o DOM e o servidor conserva os registros.
- O ensaio progressivo revela saturação do conjunto TestServer, cliente e SQLite. A contribuição de cada camada nessa faixa ainda precisa de diagnóstico específico para atribuir causa.
- Uma única janela de retenção curta e o número limitado de circuitos deixam em aberto estabilidade de longa duração e capacidade da aplicação em produção.

## 30. Critérios de aceitação individualizados

| Critério | Situação | Evidência |
| --- | --- | --- |
| Baseline anterior às mudanças e metodologia executável | ATENDIDO | Release de referência, suíte anterior, amostras e fonte do harness. |
| SQL, planos, catálogo, decks e importação | PARCIALMENTE ATENDIDO | Os volumes pedidos, statements, tempos e alocações foram medidos. Leitura de arquivo grande e expansão do deck foram observadas apenas de forma agregada ou indireta. |
| Sessão, autorização e privacidade | ATENDIDO | Verificações atuais sob o gate e antes da entrega, testes de revogação, vínculo, privacidade e reposição de aba. |
| Custo das verificações de sessão | PARCIALMENTE ATENDIDO | SQL, sincronização, reconexão e varredura acompanhados dentro dos cenários. O tempo de verificação de cada sessão não foi separado do restante da chamada. |
| Snapshots, sequência, lacunas e log extenso | ATENDIDO | Histórico de 100 a 10.000 no microbenchmark, 500 eventos no host, recuperação autenticada de lacunas e acesso completo após retomada. |
| Memória, CPU, alocação e GC | PARCIALMENTE ATENDIDO | Resultados do processo e amostras por fase. Atribuição exata por tipo de estrutura e pico contínuo não foram medidos. |
| Renderização, tarefas e limpeza | PARCIALMENTE ATENDIDO | DOM, frames e fases de limpeza medidos. Não foi instrumentada a contagem de renderizações de cada componente nem o custo separado de cada rotina agendada. |
| Carga progressiva e perfis leves, moderados e de interrupção | ATENDIDO | Resultados por nível, latências, erros, throughput, tráfego e conservação nos cenários diretos. |
| Conexão lenta, substituição de entregas e pressão de fila | PARCIALMENTE ATENDIDO | Teste determinístico de entrega bloqueada. Não há perfil de throughput e frequência de descarte em rede limitada. |
| Rotação, estabilização e investigação de vazamento | PARCIALMENTE ATENDIDO | Oito ciclos com retenção acelerada e verificação de descarte. Uma janela longa e tendência de memória sob circuitos sustentados não foram verificadas. |
| Testes e invariantes | ATENDIDO | 118 testes em Debug e Release, 1.080 passos por rodada. |
| Validação no navegador | ATENDIDO | 19 cenários na referência e na versão final, incluindo pesquisa volumosa, duas perspectivas do log e retomada por WebSocket. |
| Builds, NuGet e SQLite | ATENDIDO | Zero warnings de compilação e vulnerabilidades reportadas. Sem migrations pendentes e sem violações nos bancos temporários. |
| Branch, índice, bancos originais e escopo | ATENDIDO | HEAD, índice e três hashes iguais aos iniciais. `git diff --check` aprovado. |
| Relatório e resultados estruturados | ATENDIDO | Arquivos versionáveis e scripts reproduzíveis. Medições limitadas são identificadas em cada seção. |

## 31. Estado final do Git

O trabalho fica no diretório de trabalho da branch `Codex`. Nenhum commit, push, checkout de outra branch ou atualização do índice compõe a tarefa. A revisão de referência foi aberta em uma árvore exportada, sem trocar a branch.

O HEAD continua em `8b03321`, com 0 commits de diferença em relação a `origin/Codex` nas referências locais. Os hashes SHA-256 de `game.db`, `game.db-wal` e `game.db-shm` coincidiram com a leitura inicial. `git diff --check` e a revisão de espaços nos arquivos novos passaram.

## 32. Conclusão

1. **Medições e metodologia.** A comparação usa a linha de base anterior às alterações, com as mesmas cargas nos testes diretos e distinção explícita entre DTO, transporte e circuito. Valores sobrepostos recebem a mesma cautela que amostras únicas.
2. **Segurança, concorrência e integridade.** Foram revisados vínculo de sala, geração, revogação, ordem da validação sob o gate, descarte do recuperador de log e atomicidade da importação. Os testes funcionais passaram nas duas configurações.
3. **Regressões, arquitetura e escopo.** A operação continua em processo único com SQLite, EF Core, SignalR e Blazor Server. A paginação é a alteração funcional de navegação. Limites de deck, regras de jogo e migrations históricas foram preservados.

A implementação entrega ganhos em catálogo, alocação, escrita do catálogo e transmissão de logs longos. A aceitação global é parcial pelos critérios de atribuição detalhada de recursos, carga com destinatário lento e observação prolongada. O comportamento a 100 salas também permanece degradado no cenário medido.
