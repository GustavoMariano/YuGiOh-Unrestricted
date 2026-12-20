# Tarefa 10.1 · Internacionalização das mensagens dinâmicas

## 1. Resultado

Cada jogador pode ler os mesmos eventos do duelo em inglês ou português brasileiro. O idioma escolhido também se aplica ao histórico já recebido, aos pedidos de autorização e às visualizações temporárias. A interface da Tarefa 10 e os controles do duelo continuam os mesmos. [Modernização visual](tarefa-10-modernizacao-visual.md).

## 2. Protocolo e compatibilidade

| Contrato | Campo adicional | Informações transmitidas |
| --- | --- | --- |
| `DuelLogEntry` | `text` | Identificador numérico estável. Conforme o evento, inclui quantidade, zona, resultado do dado, pontos de vida anterior e atual, dados do resumo ou a indicação de face para uma posição em campo. |
| `PermissionView` | `summaryText` | Apelido e, conforme a ação, zona, quantidade e destino. O tipo de ação já está em `action`. |
| `SharedView` | `summaryText` | Apelido, zona e quantidade da visualização. A lista `cards` continua exclusiva da projeção autorizada. |

Os campos são opcionais e omitidos quando nulos. O servidor continua produzindo o texto original em `message` e `summary`, que clientes anteriores podem ler. A interface mostra esse texto em inglês quando recebe dados ausentes, incompletos ou um identificador desconhecido. Os campos e as sequências dos comandos, das respostas e dos recibos seguem o contrato anterior. As mensagens fixas dos recibos continuam usando os recursos existentes.

`DuelText` resolve as mensagens a partir dos recursos `.resx` para `en` e `pt-BR`. As zonas usam preposições e artigos do idioma e as contagens distinguem uma carta de várias. Apelidos são argumentos do texto, com sua grafia original. Nomes, descrições e atributos do catálogo permanecem como importados.

## 3. Privacidade e consistência

Os metadados são produzidos no mesmo ponto em que o servidor já registrava a ação ou construía seu resumo. Os eventos públicos carregam somente fatos já presentes na frase original. Os resumos estruturados não carregam identificadores de cartas, seletores opacos, nomes de cartas, descrições, imagens ou a ordem do deck. A projeção continua decidindo quem recebe a lista de cartas da visualização privada.

O servidor mantém uma única sequência de eventos. Número, data, assento e autor continuam associados à mesma entrada. O idioma é aplicado pelo circuito Blazor ao conteúdo já recebido, sem emitir comandos no GameHub. A janela de atualização do servidor mantém 24 eventos, as páginas de recuperação mantêm até 256 e o componente renderiza até 50 por vez.

## 4. Validação funcional e evidências

Os 22 cenários passaram no Edge 159.0.4402.55, incluindo os 19 anteriores. Na mesma partida, um jogador manteve inglês e o outro mudou para português com um pedido pendente. Os números, a ordem do log e o pedido permaneceram iguais. Foram verificados compra, movimento, embaralhamento, posição, pontos de vida, dados, moedas, aprovação, recusa, cancelamento, consentimento geral e revogação, visualização temporária e encerramento.

O ensaio também trocou o idioma em uma página antiga do log, retomou a janela mais recente e interrompeu o WebSocket do jogador em português. Após a reconexão, os dois circuitos apresentaram a mesma sequência de 50 eventos, de 29 a 78, antes do encerramento. A visualização temporária mostrou a carta somente ao solicitante.

| Estado da mesma partida | Inglês | Português |
| --- | --- | --- |
| Pedido pendente após trocar o idioma | [Solicitante](tarefa-10-01-capturas/pending-en.png) | [Jogador afetado](tarefa-10-01-capturas/pending-pt.png) |
| Visualização autorizada | [Solicitante com a carta](tarefa-10-01-capturas/shared-en.png) | [Jogador afetado com o resumo](tarefa-10-01-capturas/shared-pt.png) |
| Histórico após reconexão | [Log em inglês](tarefa-10-01-capturas/history-en.png) | [Log em português](tarefa-10-01-capturas/history-pt.png) |
| Encerramento | [Estado final](tarefa-10-01-capturas/finished-en.png) | [Estado final](tarefa-10-01-capturas/finished-pt.png) |

As oito capturas mostram contas, cartas e sala sintéticas em duas sessões simultâneas. O cenário específico é executado pelo roteiro do navegador com `YGO_BROWSER_EVIDENCE=1`.

## 5. Testes automatizados e integridade

- Restore realizado. Builds Debug e Release concluíram com zero avisos e zero erros.
- 142 testes passaram em cada configuração, com zero falhas e zero ignorados. Os 134 existentes, incluindo os 1.080 passos de invariantes, foram preservados. Os oito novos casos cobrem singular e plural, identificação dos eventos, fallback, JSON anterior e atual, privacidade das projeções e recuperação do histórico.
- A auditoria de dependências diretas e transitivas reportou zero vulnerabilidades na solução e no benchmark.
- Os bancos temporários passaram em `integrity_check` e `foreign_key_check`, com as sete migrations históricas.

## 6. Desempenho

### Clientes SignalR diretos com 25 partidas

Foi repetido o modo `stability ... soak 1.25` em Release, no Kestrel em loopback, com WebSockets. A comparação usa os três primeiros ciclos moderados de cada versão, com 25 salas, 50 clientes, 650 comandos, cinco retomadas e até 29 eventos por partida. A primeira rodada de cada versão, com até 189 eventos e 810 comandos, foi analisada à parte. A referência histórica é o perfil moderado de 25 salas da Tarefa 07.1. [Resultados da Tarefa 07.1](tarefa-07-01-validacao-desempenho.md#6-resultados-por-quantidade-de-partidas).

| Mediana das rodadas comparáveis | Tarefa 07.1 | Antes da alteração | Com metadados |
| --- | ---: | ---: | ---: |
| p95 de confirmação do comando | 477 ms | 470 ms | 462 ms |
| p95 de entrega | 455 ms | 481 ms | 449 ms |
| p95 de sincronização explícita | — | 473 ms | 594 ms |
| Mediana da retomada | 343 ms | 247 ms | 266 ms |
| Comandos por segundo | 65,6 | 66,4 | 68,0 |
| JSON das atualizações por rodada | 12,6 MB | 12,30 MB | 13,22 MB |
| JSON por atualização recebida | — | 11.265 B | 12.044 B |
| Pico de working set do servidor | 183 MB | 190 MB | 189 MB |

As 100 partidas e as 20 retomadas das quatro rodadas com metadados concluíram, assim como as 125 partidas e 25 retomadas das cinco rodadas anteriores. A fila amostrada teve até uma projeção por conexão, e o runtime encerrou sem salas remanescentes. O JSON por atualização cresceu 6,9%. Na rodada com 189 eventos, o volume passou de 13,23 para 14,33 MB. O p95 de sincronização subiu no recorte. Os tempos absolutos variam entre rodadas e a amostra mede clientes diretos em rede local.

### Serialização e recuperação do histórico

Uma sonda local em Release serializou e desserializou os mesmos DTOs com os metadados presentes e omitidos, usando `System.Text.Json`. A tabela usa a mediana de sete rodadas com 600 operações por rodada e ordem alternada, após aquecimento. O lote de histórico tem 256 entradas representativas de rolagens, alterações de vida, pedidos e movimentos. Os tamanhos são dos DTOs JSON, antes do envelope SignalR.

| DTO | JSON antes → depois | Serialização antes → depois | Desserialização antes → depois |
| --- | ---: | ---: | ---: |
| Projeção com 24 eventos | 15.495 → 16.925 B | 32,8 → 35,5 µs | 99,6 → 122,8 µs |
| Lote de histórico com 256 eventos | 33.309 → 47.524 B | 86,3 → 142,7 µs | 175,9 → 528,4 µs |

### Renderização no navegador

No ensaio de 120 ações, o log chegou a 160 eventos e manteve 50 renderizados. A mediana de ação até atualização foi de 15,69 ms e o p95 de 21,48 ms, ante 15,33 e 21,45 ms na Tarefa 10. Os dois circuitos receberam 635.218 bytes, ante 637.258 na referência. Essa medida é do Blazor no navegador, enquanto a tabela acima mede os DTOs enviados aos clientes diretos do GameHub.

A recuperação do WebSocket no cenário de regressão levou 4,35 s, ante 4,25 s na Tarefa 10. No cenário bilíngue, a recuperação levou 4,96 s e conservou a janela e a ordem dos eventos. Esses tempos incluem a espera de reconexão configurada na bancada. [Medições de navegador da Tarefa 10](tarefa-10-modernizacao-visual.md#11-avaliação-de-desempenho).

## 7. Estado do repositório

A branch `Codex` permaneceu em `c60807b`. As alterações de trabalho da Tarefa 10 já estavam presentes e foram preservadas. O HEAD e o índice não mudaram. Nenhum commit ou push foi realizado. O SHA-256 do SQLite definitivo permaneceu idêntico. Nenhuma migration, regra, política de autenticação, autorização ou dependência foi alterada. `git diff --check` passou.

## 8. Limitações da validação

A comparação de desempenho usa amostras no mesmo computador em loopback. O navegador foi executado pelo Edge headless, sem aparelhos físicos. Clientes anteriores e eventos sem parâmetros estruturados exibem o texto inglês compatível.
