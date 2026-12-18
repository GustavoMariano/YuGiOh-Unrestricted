# Tarefa 06 · Concorrência, reconexão e ciclo de vida multiplayer

## 1. Resumo executivo

A presença na mesa acompanha a conexão do navegador com o circuito Blazor e a associação válida ao GameHub. Retomar um vínculo recupera a revisão, a sequência e o estado do servidor. Uma nova aba substitui a anterior sem permitir que tentativas automáticas da aba antiga tomem o assento de volta. As projeções são capturadas sob a trava da sala e entregues por destinatário depois da mutação. Salas sem jogadores têm prazo de retenção configurável. O SQLite registra apenas a fase operacional necessária para indicar que um duelo perdeu seu estado após reinício ou expiração.

## 2. Estado inicial

O checkout estava limpo na branch `Codex`, HEAD `b9b7796` (`Codex 05`), em alinhamento com `origin/Codex`. A execução inicial aprovou 97 testes em Debug, inclusive as três sementes de invariantes de 360 passos cada. A solução permaneceu no SDK .NET 10.0.405, ASP.NET Core 10.0.16, Blazor Server, SignalR, EF Core 10.0.16 e SQLite.

A implementação atual foi comparada com a auditoria original e com as cinco tarefas anteriores. [Auditoria original](../../YuGiOh-Unrestricted_Audit_V1/00_INDEX.md) · [Tarefa 01](tarefa-01-modernizacao.md) · [Tarefa 02](tarefa-02-autenticacao-seguranca.md) · [Tarefa 03](tarefa-03-autorizacao-permissoes-privacidade.md) · [Tarefa 04](tarefa-04-integridade-banco-dados.md) · [Tarefa 05](tarefa-05-integridade-duelos.md).

## 3. Problemas confirmados

- A presença vinha da conexão interna do servidor. O navegador podia perder `/_blazor` e deixar essa conexão ativa, assim como permissões e visualizações ligadas a ela.
- O `Reconnected` voltava a executar a mesma operação de entrada inicial. Duas abas podiam disputar o assento. O callback do ID antigo já tinha proteção básica, mas o contrato de retomada não diferenciava a página nova da página substituída.
- O gate da sala ficava retido durante o envio de cada snapshot. Um destinatário lento podia atrasar o outro jogador mesmo que a mutação já tivesse sido concluída.
- O runtime deduplicava pela sequência, mas um cliente que perdia a resposta não recuperava o resultado associado à última sequência.
- Todas as salas vivas permaneciam no dicionário até o final do processo. Ao perder o estado em memória, o servidor podia criar uma mesa nova para o mesmo registro de partida.
- O componente iniciava a conexão na primeira renderização e descartava o objeto no fim. Faltavam associação ao ciclo do circuito, tratamento de troca do parâmetro de sala e cancelamento explícito das tentativas em andamento.

## 4. Arquitetura das conexões

```mermaid
flowchart LR
    Browser[Navegador] -->|/_blazor| Circuit[Circuito Blazor Server]
    Circuit --> Battle[Battle e presença do circuito]
    Battle -->|Cliente .NET autenticado em /gamehub| Hub[GameHub]
    Hub --> Seats[Assentos e sessão no SQLite]
    Hub --> Room[MatchRuntime e DuelState por sala]
    Battle -->|Perda ou saída da página| Room
    Room -->|Projeção específica por conexão| Queue[Entrega limitada fora do gate]
    Queue --> Battle
```

O novo observador usa a conexão existente do circuito. A página continua com uma única conexão .NET ao GameHub por tentativa ativa. O servidor preserva o contrato `Execute` como caminho único para comandos de jogo.

## 5. Ciclo de vida do circuito Blazor e GameHub

`DuelCircuitPresence`, com escopo de circuito, recebe `OnConnectionUpAsync`, `OnConnectionDownAsync` e fechamento do Blazor. `Battle` cria um trabalho vinculado à sala depois da renderização interativa. A queda de `/_blazor` suspende diretamente a associação conhecida ao GameHub, mesmo se o transporte interno ainda estiver funcional. Navegar para fora, trocar o código ou descartar o componente encerra sua tentativa e remove a assinatura. Um callback referente a outra página ou a um ID de transporte antigo é ignorado.

A página valida a sessão persistida e o assento em toda entrada ou retomada. `GameCredential` mantém o bearer server-side de até dois minutos. Cada conexão .NET solicita credencial atualizada ao iniciar. O GameHub verifica identidade, sessão e vínculo ao processar comandos. Sessão revogada ou expirada perde a capacidade de executar ou receber novas projeções. A limpeza periódica também revalida conexões ociosas. [Eventos de ciclo de vida do circuito](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.components.server.circuits?view=aspnetcore-10.0).

## 6. Mecanismo de presença dos jogadores

Um assento vinculado é **conectado**. Perda de circuito ou transporte retira o vínculo e mostra **reconectando** durante o prazo curto configurável, de 20 segundos por padrão. Depois desse prazo, a limpeza publica **desconectado**. Uma saída explícita ou sessão inválida pode ir diretamente para desconectado. A retenção começa quando o último vínculo válido termina, independentemente do indicador de reconexão.

O snapshot só contém estado público de presença, número de assento e nickname já públicos. ID de sessão, bearer, IP e identidade interna da conexão não são exibidos na interface.

## 7. Estratégia de reconexão

O navegador usa a reconexão padrão do Blazor, com mensagem de reconexão no documento. A recuperação do GameHub usa uma tentativa imediata e novas tentativas após 1, 2, 5 e 10 segundos, com até 8 segundos para cada negociação e sincronização. A tentativa é vinculada à página e cancelada ao sair. Sem circuito ativo o cliente espera sua recuperação. Se o primeiro `JoinBattle` foi enviado e sua resposta se perdeu antes de informar qualquer geração, a página pede reentrada explícita para evitar que um retry inicial se passe por uma aba nova.

Em uma recuperação com vínculo conhecido, a página verifica a sessão, busca o assento persistido, emite nova credencial, chama `ResumeBattle` e confirma a projeção em `RequestSync`. Ações ficam desabilitadas até essa confirmação. O tabuleiro público exibido pode permanecer visível durante a indisponibilidade, acompanhado de indicação de conexão. A área temporária é limpa no componente e ocultada no navegador durante a interrupção do circuito. Sessão inválida encerra a tentativa e remove a mesa local. [Reconexão do Blazor](https://learn.microsoft.com/en-us/aspnet/core/blazor/fundamentals/signalr?view=aspnetcore-10.0) · [Comportamento do cliente .NET SignalR](https://learn.microsoft.com/en-us/aspnet/core/signalr/dotnet-client).

## 8. Recuperação do estado

O vínculo retoma o mesmo agregado em memória. Cartas, ordem do deck, zonas, posições, visibilidade, pontos de vida, sorteios, fase, log, revisão e próxima sequência são os do servidor. A reconexão não carrega o deck original nem reinicializa o duelo. A preparação mantém a composição selecionada. O `Ready` do assento que perdeu a conexão é cancelado na preparação, seguindo a política anterior. Um duelo encerrado continua encerrado enquanto o agregado estiver retido.

## 9. Tratamento de múltiplas abas

A entrada explícita de uma nova conexão incrementa a geração do assento. A retomada exige a geração vigente e pode substituir somente o transporte daquele vínculo. Cada entrada permanece vinculada a um único código de sala. Toda mutação e desconexão precisa corresponder ao ID da conexão atual. A ordem é definida pelo gate do servidor. Uma conexão antiga perde o acesso e a retomada automática recebe mensagem de que foi substituída. Abrir a página novamente é uma nova entrada explícita, e não parte de um ciclo de retomada.

## 10. Estratégia de sequência e idempotência

Cada assento mantém `NextSequence` e um recibo da última sequência consumida, disponível só para ele. A sequência atual é consumida mesmo quando a operação recebe uma rejeição validada. Qualquer sequência anterior ou futura recebe `OutOfSequence`, inclusive quando o cliente troca o conteúdo de um comando antigo. O estado de deduplicação é constante por assento. A sequência continua avançando ao trocar de transporte ou de aba enquanto o agregado existir.

Uma chamada sem resposta é ambígua até sincronizar. Se o recibo corresponde à sequência pendente, a página informa o resultado confirmado. Se o próximo número ainda não avançou, a página indica que a ação não chegou. Se outra sequência ocupou o único recibo, a página mostra o estado sincronizado e pede conferir o tabuleiro antes de repetir. Nenhuma operação ambígua é reenviada automaticamente. A garantia é execução no máximo uma vez por sequência, com recuperação da projeção e do recibo disponível.

## 11. Revisões e sincronização

O servidor captura uma revisão coerente sob o gate. A página só aplica snapshots da sala atual, da geração esperada e da tentativa de transporte ativa. `DuelProjectionCursor` rejeita regressões e eventos repetidos. Durante a sincronização, a página pode aproveitar a projeção mais recente recebida no mesmo transporte e na mesma geração. Mudar de sala reinicia a representação local. Uma projeção anterior com visualização concedida não sobrescreve sua revogação já conhecida pela página.

## 12. Concorrência entre comandos

Compras, movimentos, vida, sorteios, pedidos, aprovação, cancelamento, troca de conexão e encerramento passam pela trava assíncrona da sala. A aprovação continua revalidando instâncias, zonas e sessão do solicitante. Disputas pelo mesmo slot têm no máximo um movimento aceito. Se revogar consentimento concorre com uma compra sobre a pilha adversária, a compra pode ter sido executada antes da revogação ou tornar-se um pedido depois dela. Um encerramento pode fechar o duelo antes ou depois de uma ação já em processamento. As duas ordens preservam quantidade, posições, sequência e log.

## 13. Isolamento entre partidas

O dicionário de processo é indexado pelo GUID persistido da sala. Cada agregado tem gate próprio e cada ocupante tem um canal de entrega próprio. A segunda sala usa um roster e uma conexão distintos mesmo quando a conta já participa de outra. O hub impede trocar o código dentro de uma conexão ativa. Referências de cartas, permissões, sequência e log são avaliados apenas no agregado vinculado.

## 14. Tratamento de conexões lentas

Cada vínculo mantém no máximo uma projeção aguardando envio e uma em execução. A captura ocorre sob o gate e usa DTOs independentes dos objetos mutáveis do tabuleiro. Antes de montar uma revisão nova, o runtime invalida o envio da anterior. A fila mantém a revisão disponível mais recente, e callbacks de cancelamento não são aguardados sob a trava da sala. Cada envio revalida a sessão e tem timeout padrão de 5 segundos. Um cliente lento não retém o gate nem uma fila ilimitada. O último snapshot contém o histórico inteiro, portanto substituir uma projeção anterior não remove eventos públicos.

## 15. Falhas de entrega

Uma falha de entrega não desfaz uma mutação confirmada. O vínculo afetado é encerrado quando o envio vigente falha ou ultrapassa o prazo. O oponente continua com sua própria fila e observa a revisão posterior. Uma tentativa obsoleta cancelada pela chegada de uma revisão melhor não é tratada como quebra de conexão. A autorização é consultada antes do envio. Bytes já entregues ou em trânsito não podem ser recolhidos. Se chegarem depois de uma revisão nova ou de outra geração, a página os descarta.

## 16. Permissões durante desconexão

A retirada do vínculo encerra as visualizações associadas ao assento, cancela solicitações pendentes associadas e desmarca o consentimento geral daquele jogador. A retomada não restaura nenhuma dessas concessões. O adversário conectado pode agir sobre os próprios recursos. Uma ação que depende da autorização do jogador ausente recebe feedback de indisponibilidade. A desconexão não altera cartas, vida ou o resultado do duelo.

## 17. Política de expiração

| Opção do ambiente | Padrão | Uso |
| --- | --- | --- |
| `DuelRuntime__RetentionSeconds` | 1800 | Prazo após a perda do último vínculo válidamente conectado. Aplica-se nas fases de preparação, ativa e encerrada |
| `DuelRuntime__ReconnectingSeconds` | 20 | Tempo do indicador de reconexão antes de apresentar desconectado |
| `DuelRuntime__SweepSeconds` | 5 | Intervalo da limpeza, da revisão de presença e da revalidação ociosa |
| `DuelRuntime__SendTimeoutSeconds` | 5 | Prazo de cada envio vigente para um vínculo |

O relógio vem de `TimeProvider`. Voltando antes do prazo, o jogador autorizado cancela a expiração. No instante do prazo ou depois, a retomada é recusada mesmo se a limpeza ainda não tiver executado. A rotina pula um gate ocupado e aplica o descarte sem remover instâncias diferentes da que foi avaliada. Uma falha temporária de escrita mantém a sala vencida fechada e a limpeza tenta registrar a expiração novamente. Nenhum descarte ocorre com pelo menos um vínculo conectado.

## 18. Limpeza e descarte de recursos

A saída cancela tentativas, remove a assinatura do componente, invalida o ID do vínculo e descarta a conexão .NET. Encerrar um vínculo cancela a fila, o envio atual e suas fontes de cancelamento. O trabalho de entrega é removido da coleção de trabalhos ativos ao terminar. A limpeza periódica usa `PeriodicTimer` cancelável e termina na parada do host. A parada aguarda as entregas canceladas antes do descarte dos serviços. Expiração libera a referência ao agregado completo, incluindo o tabuleiro, o log, o recibo e as solicitações.

## 19. Comportamento após reinicialização

Sala nova ainda em preparação pode iniciar nova preparação, pois nunca começou um duelo. Salas marcadas como iniciadas ou encerradas cujo agregado sumiu são informadas como interrompidas. Salas vencidas têm mensagem própria. Registros anteriores à migration são identificados como indeterminados e ficam indisponíveis, preservando seus vínculos. A mensagem impede apresentar um duelo perdido como mesa nova ou restaurada.

## 20. Limitações da arquitetura de processo único

As garantias de ordenação, idempotência, presença e retenção operam no processo que possui o agregado. O SQLite conserva apenas metadados operacionais e o roster. Hospedar várias réplicas sem coordenação deixa cada processo sem acesso ao estado da outra réplica. Escalabilidade horizontal futura exigiria propriedade exclusiva de cada sala, roteamento consistente, distribuição de presença e projeções e uma estratégia para durabilidade e recuperação do estado.

## 21. Alterações de persistência

`20261218171644_TrackDuelLifecycle` acrescenta `Matches.RuntimeStatus` como `INTEGER NOT NULL DEFAULT 0`. Os valores representam indeterminado, aguardando, iniciado, encerrado e expirado. Novas salas escrevem explicitamente o estado aguardando. Início, encerramento e expiração atualizam a fase com condição sobre o estado anterior registrado. A fase de início ou fim é gravada antes da transição correspondente em memória. Uma falha conhecida de escrita rejeita o comando. Nenhum conteúdo de carta, log, sessão de visão, sequência ou projeção entra no SQLite. A migration nova e o snapshot mantêm o histórico anterior intacto. [ALTER TABLE no SQLite](https://sqlite.org/lang_altertable.html).

## 22. Arquivos criados e modificados

| Caminho | Alteração |
| --- | --- |
| `YuGiOh-Unrestricted.Core/Models/{DuelProtocol,Match}.cs` | Presença, geração, recibo e fase operacional persistível |
| `YuGiOh-Unrestricted.Infrastructure/{Data/GameDbContext.cs,Security/MatchSeats.cs,Migrations/}` | Coluna de fase, controle das transições, criação com fase explícita e migration |
| `YuGiOh-Unrestricted.Hubs/{GameHub,GameConnections}.cs` | Entrada e retomada separadas, associação à conexão, revalidação e envio individual cancelável |
| `YuGiOh-Unrestricted.Hubs/Runtime/{DuelBoard,DuelState,MatchRuntime,DuelDelivery,DuelRuntimeOptions}.cs` | Presença, último recibo, trava por sala, fila por vínculo, retenção e limpeza |
| `YuGiOh-Unrestricted/Security/DuelCircuitPresence.cs` e `YuGiOh-Unrestricted/Program.cs` | Observação do circuito, registro da política e ciclo do serviço de limpeza |
| `YuGiOh-Unrestricted/Pages/{Battle.razor,Battle.razor.cs,DuelProjectionCursor.cs,DuelParticipant.razor,_Host.cshtml}` e `wwwroot/css/site.css` | Reconexão da página, filtro de snapshots, controles e indicadores |
| `YuGiOh-Unrestricted.Tests/Integration/` e `YuGiOh-Unrestricted.Tests/Persistence/` | Ensaios de reconexão, ordenação, privacidade, expiração, entrega e preservação de dados |

## 23. Testes anteriores e novos

Os 97 testes anteriores foram preservados. As expectativas de schema passaram a incluir a migration nova, e os `INSERT` de teste passaram a indicar explicitamente as colunas preexistentes. O teste de entrega da Tarefa 05 passou a observar o efeito assíncrono fora do gate. A suíte conserva os 1.080 passos de invariantes por execução nas mesmas sementes `5129`, `27017` e `20261218`.

Os 16 novos casos abrangem retomada com resposta ausente, recibo de rejeição, duplicação de sorteios, substituição de conexão, retorno simultâneo, descarte tardio, privacidade, relógio controlado, perda do processo, concorrência de ações e de permissões, isolamento de salas, envio lento, timeout de entrega e upgrade/downgrade da migration.

## 24. Evidências dos testes de concorrência e reconexão

| Evidência | Como foi exercitada |
| --- | --- |
| Comando sem confirmação e retomada | Cliente .NET sobre SignalR LongPolling, `SendAsync` sem resposta de invocação, observação no outro jogador, parada de transporte e `ResumeBattle` em nova conexão. Compra, ordem, revisão, vida, próximo número e recibo conferidos |
| Aba velha e notificações atrasadas | Conexões SignalR simultâneas da mesma conta, reentrada explícita, tentativa de comandos pelo transporte abortado e invocação tardia do callback com o ID anterior |
| Ordenação e isolamento | Duas conexões SignalR disputam slot, sorteiam a ordem entre compra e embaralhamento, alteram vida, aprovam ou cancelam e disputam encerramento. Outra sala da mesma conta mantém histórico e fase distintos |
| Permissão e privacidade | Fechamento direto do vínculo da página em teste, seguido por nova conexão real. A visualização e o consentimento não retornam. Cursor exercitado com revisão regressiva, geração diferente e outro código |
| Entrega lenta e cancelamento | Transportador simulado no host de testes, com um envio bloqueado e token controlável. Encerrar a visualização conclui enquanto o envio está bloqueado, e o DTO anterior não chega ao destinatário. Exceder o prazo de entrega retira somente o vínculo lento |
| Expiração e retomada | `TimeProvider` manual, `SweepAsync` observado e invocações reais SignalR antes e no limite do prazo. Há casos ativo e encerrado, com um assento ainda presente, com ambos fora e com retomada que cancela a expiração anterior |
| Perda do processo | Dois hosts novos e sequenciais usando a mesma base sintética. O segundo não recria o duelo iniciado ou encerrado. Sala nova e ainda não iniciada permanece disponível |
| Sessão e assentos | Regressões de autenticação com expiração, revogação, tentativa de reconexão com bearer antigo e acesso de terceiro continuam passando. Os cenários de rede do navegador são detalhados separadamente |

## 25. Resultados dos builds

| Comando ou verificação | Resultado |
| --- | --- |
| `dotnet restore YuGiOh-Unrestricted.sln -p:NuGetAuditMode=all` | Saída zero |
| `dotnet build YuGiOh-Unrestricted.sln -c Debug --no-restore` | Zero avisos e zero erros |
| `dotnet build YuGiOh-Unrestricted.sln -c Release --no-restore` | Zero avisos e zero erros |
| `dotnet test --solution YuGiOh-Unrestricted.sln -c Debug --no-build --no-restore` | 113 aprovados, zero falhas e zero ignorados |
| `dotnet test --solution YuGiOh-Unrestricted.sln -c Release --no-build --no-restore` | 113 aprovados, zero falhas e zero ignorados |
| `dotnet ef migrations has-pending-model-changes` | Modelo e snapshot em alinhamento |
| Instalação nova e upgrade de SQLite sintético | Sete migrations aplicadas. A base anterior preservou o registro de sala com estado indeterminado |
| `PRAGMA integrity_check` e `PRAGMA foreign_key_check` | `ok` e nenhuma violação nas bases temporárias validadas |

A aplicação das migrations do zero continua registrando o aviso operacional histórico de `AddMatchPlayers`. O aviso não aparece como warning da compilação e a migration anterior foi preservada.

## 26. Auditoria de dependências

`dotnet list YuGiOh-Unrestricted.sln package --vulnerable --include-transitive --format json --no-restore` abrangeu os cinco projetos e não reportou vulnerabilidades diretas ou transitivas. Nenhuma versão de dependência foi alterada.

## 27. Validação no navegador

Microsoft Edge em loopback, base SQLite temporária migrada e contas/cartas sintéticas. Dois contextos separados jogaram o duelo. Houve um contexto de terceiro, uma segunda aba com a mesma conta do host e um viewport móvel. Foram aprovados 17 grupos de cenários. A queda abrupta foi induzida por um proxy de laboratório que fechou os dois lados do WebSocket do circuito de um jogador enquanto o GameHub interno continuou acessível pelo host. O harness conferiu que um WebSocket estabelecido foi encerrado e que outro abriu ao liberar o proxy. As recuperações abaixo distinguem essa interrupção de navegação e reload.

| Passo solicitado | Evidência no Edge |
| --- | --- |
| 1 · Criar e iniciar | Cadastro, decks, sala, seleção e `Ready` completaram nos dois contextos |
| 2 · Atualizar um jogador | O WebSocket de A foi substituído e a mesa voltou com os mesmos pontos e log |
| 3 · Atualizar os dois | Os dois WebSockets foram substituídos. Mão, log e mesa voltaram sem novo início |
| 4 · Desconectar abruptamente | O proxy fechou o WebSocket de B. A viu a presença alterada sem navegar |
| 5 · Restabelecer | O proxy liberou B, um WebSocket novo foi observado e a mesa reativou os comandos |
| 6 · Continuar após recuperar | B realizou sorteio e o outro contexto recebeu o novo registro |
| 7 · Preservar cartas, vida e log | As páginas mantiveram as quantidades, 7900 de vida antes da queda e o mesmo histórico após os reloads |
| 8 · Continuar enquanto o outro está desconectado | A alterou sua vida para 7825 enquanto B estava fora |
| 9 · Recuperar o que mudou durante a ausência | B viu 7825 e o histórico atualizado após retomar |
| 10 · Abrir segunda aba | Outra aba com a mesma conta recebeu o assento. A primeira recebeu mensagem de substituição |
| 11 · Impedir comandos da substituída | Os controles da aba substituída ficaram desabilitados no navegador. A rejeição de um envio pela conexão antiga foi exercitada no teste SignalR |
| 12 · Perder a conexão com visão ativa | O fechamento do WebSocket ocorreu durante a visão autorizada do deck do adversário |
| 13 · Voltar sem restaurar a visão | A lista temporária foi removida e não reapareceu na retomada |
| 14 · Perder conexão com consentimento geral | O checkbox de B estava marcado no início da interrupção |
| 15 · Retomar sem consentimento geral | O checkbox voltou desmarcado. A nova visualização passou a exigir autorização |
| 16 · Encerramento manual | O fim e o registro correspondente apareceram para ambos |
| 17 · Logout | Após sair, o contexto não abriu a mesa pelo link da sala |
| 18 · Expiração controlada | A sala encerrada ficou sem jogadores, gravou a fase expirada com prazo de 12 segundos e passou a apresentar a mensagem específica de expiração |

O favicon ausente, a rejeição de sala cheia, a substituição de conexão, o erro de transporte induzido e a tentativa em sala vencida produziram avisos esperados. O teste também preservou compra, movimentação entre lados, permissões, visualizações, sorteios e transferência de controle da Tarefa 05.

## 28. Matriz de resolução da auditoria original

| Item | Estado | Evidência |
| --- | --- | --- |
| I02 · Sessão sem identidade garantida | RESOLVIDO | Sessão e credencial revalidadas antes de nova associação, comando e entrega |
| I04 · Comandos sem vínculo ao participante | RESOLVIDO | O assento persistido é obrigatório. A nova geração revoga o transporte antigo |
| I05 · Estado completo exposto no canal de duelo | RESOLVIDO | Projeções individuais, obsolescência por revisão e geração e descarte de acesso de conexão perdida |
| I08 · Movimento parcial ou sobrescrita | RESOLVIDO | Invariantes e operações anteriores preservados. O teste de disputa confirma um único ocupante |
| I09 · Snapshot fora da trava e sem versão | RESOLVIDO | Captura sob gate, entrega fora dele e filtros de geração e revisão |
| I10 · HubConnection sem descarte explícito | RESOLVIDO | A página remove assinaturas, cancela o trabalho, libera o vínculo e descarta a conexão em saída e troca de rota |
| I11 · Partidas em memória sem remoção ou coordenação | PARCIALMENTE RESOLVIDO | Expiração e descarte implementados em processo único. Coordenação entre instâncias permanece fora do escopo |
| I24 · Ausência de suíte automatizada | PARCIALMENTE RESOLVIDO | 113 casos aprovados com concorrência, rede e ciclo de vida. Carga de produção e implantação distribuída não exercitadas |
| I32 · Prontidão e sorteios reentrantes | RESOLVIDO | Reenvios, retomadas e respostas ausentes preservam a sequência, o resultado e a inicialização única |

## 29. Problemas pendentes

- O estado integral continua limitado ao processo. Um estado perdido após reinício fica indisponível e não é refeito. A migração marca registros históricos como indeterminados porque o estado anterior não pode ser inferido.
- Uma primeira associação cuja resposta se perde antes de informar a geração exige reentrada explícita. A retomada automática cobre vínculos já conhecidos. Um recibo que foi substituído por uma sequência posterior não oferece confirmação detalhada retroativa.
- O prazo exato de detecção da ausência física do navegador depende do transporte. O servidor age assim que Blazor, SignalR ou a validação de sessão reportam a perda. As filas protegem o envio futuro. Mensagens em trânsito ou anteriormente exibidas seguem os limites documentados.
- Desempenho sob carga de produção, medição prolongada de recursos e compartilhamento do tabuleiro entre instâncias não foram exercitados. Logs de salas que continuam com participante conectado permanecem disponíveis durante seu ciclo de vida.

## 30. Critérios de aceitação individualizados

| Critério | Estado | Evidência |
| --- | --- | --- |
| Estabelecer baseline e reavaliar o código da auditoria | ATENDIDO | 97 testes iniciais e matriz da seção 28 |
| Distinguir navegador, circuito, conexão interna e sessão | ATENDIDO | Serviço de presença e queda real do WebSocket enquanto o host continuou disponível |
| Atualizar presença e bloquear operações durante a recuperação | ATENDIDO | Estados por assento, controles no navegador e teste de perda de circuito |
| Retomar validando conta, assento e credencial | ATENDIDO | Retomada SignalR, testes de expiração/revogação e rejeição do terceiro |
| Recuperar cartas, ordem, vida, fase, log, revisão e sequência | ATENDIDO | Comparações da suíte, reload único e duplo e interrupção real no Edge |
| Substituir aba sem interferência de callbacks velhos | ATENDIDO | Geração do assento, comparação de IDs e testes de segunda aba e desconexão tardia |
| Não reexecutar uma operação com resposta perdida ou reenvio | ATENDIDO | Envio SignalR sem resposta, recibos de sucesso e rejeição, reenvios de compra e dado e 1.080 passos de invariantes |
| Ignorar revisão antiga, geração antiga e código errado | ATENDIDO | Cursor de projeção testado e envio privado em atraso cancelado |
| Serializar disputas e conservar estado | ATENDIDO | Disputa de slot, compra e embaralhamento, vida, aprovação e cancelamento, permissão, desconexão e fim |
| Isolar salas independentes | ATENDIDO | Mesma conta ligada a duas salas em conexões distintas e navegação cruzada por hub recusada |
| Entregar snapshots sem reter o gate em transporte lento | ATENDIDO | Teste de envio bloqueado, cancelamento posterior e isolamento de timeout |
| Preservar a mutação confirmada quando falhar a entrega | ATENDIDO | IOException injetada após compra, revisão confirmada e recuperação no vínculo substituto |
| Fechar permissões e visões sem apagar a mesa na perda de vínculo | ATENDIDO | Regressões LongPolling e perda real do WebSocket com consentimento e visão ativos |
| Preservar sala com usuário presente e respeitar retenção | ATENDIDO | Relógio manual, retomada antes do prazo e despejo no prazo, inclusive com duelo encerrado |
| Liberar filas e recursos ao desconectar, expirar e desligar | ATENDIDO | Fila limitada, cancelamento, parada do serviço, remoção do agregado e fixtures que fecham o SQLite |
| Informar corretamente uma sala velha, expirada ou perdida em reinício | ATENDIDO | Testes de dois hosts e migration, além de mensagem de expiração no Edge |
| Aplicar e verificar migrations, SQLite e dependências | ATENDIDO | Banco novo, upgrade sintético, PRAGMAs, ausência de diferenças do modelo e NuGet sem avisos |
| Cumprir os 18 cenários funcionais pedidos do navegador | ATENDIDO | Tabela na seção 27 e evidência de rejeição no hub para complemento da aba substituída |
| Preservar originais, branch, índice e versões históricas | ATENDIDO | Hashes e verificações da seção 31 |
| Validar escalabilidade horizontal e carga de produção | NÃO VERIFICADO | Fora da arquitetura de processo único desta tarefa |

## 31. Estado final do Git

`Codex`, HEAD `b9b7796`, sem divergência de `origin/Codex` e com índice igual ao registro inicial. As alterações estão no working tree. Nenhum commit, push ou troca de branch foi realizado. `git diff --check` passou. As migrations anteriores e as dependências permanecem iguais. Os hashes SHA-256 de `game.db`, `game.db-wal` e `game.db-shm` coincidiram antes e depois. Nenhum conteúdo ou hash dos arquivos originais é divulgado.

## 32. Conclusão

- **Concorrência, atomicidade e idempotência.** A revisão verificou a ordem no gate, a deduplicação por sequência e o recibo pós-reconexão. A entrega foi isolada da mutação e a falha de transporte foi ensaiada antes e depois da sincronização.
- **Conexões, segurança e privacidade.** Os testes confrontaram presença real do circuito com a conexão interna, substituição de aba, revalidação e projeções privadas atrasadas. A rodada de navegador repetiu a interrupção real do WebSocket com permissão e visualização ativas.
- **Ciclo de vida, descarte e regressões.** Uma rodada inicial encontrou handles de SQLite de teste ainda ocupados no encerramento do host. A parada passou a aguardar as filas canceladas antes do descarte dos serviços. Expiração, upgrade, reinício e as suítes completas foram repetidos depois da revisão.

A tarefa conclui o ciclo de vida funcional e operacional em processo único. A suíte passou de 97 para 113 testes, preservando as três sequências de invariantes de 360 passos em cada configuração.
