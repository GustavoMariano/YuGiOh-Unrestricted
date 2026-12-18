# Tarefa 03 · Autorização, permissões, privacidade e log de duelo

## 1. Resumo executivo

A autorização do deck passou para a consulta de persistência, e a participação no duelo passou a depender do assento gravado pelo lobby no SQLite. O GameHub recebe um comando tipado, resolve o autor a partir da sessão e aplica apenas alterações técnicas permitidas. O estado interno nunca é usado como contrato de transporte. Cada conexão recebe uma projeção que combina suas próprias cartas, informação pública do adversário e visualizações temporárias explicitamente autorizadas. O log é público entre os participantes, ordenado pelo servidor e associado à partida em memória.

## 2. Estado inicial

Branch `Codex`, commit inicial e final `09c54dd` (Tarefa 02), em alinhamento com `origin/Codex`. Working tree e índice estavam limpos. A suíte de referência aprovou 48 testes com .NET SDK 10.0.405. O mesmo SDK isolado, ASP.NET Core 10.0.16, Blazor Server, SignalR e EF Core/SQLite da Tarefa 01 foram usados. Consulte os relatórios das [Tarefas 01](tarefa-01-modernizacao.md) e [02](tarefa-02-autenticacao-seguranca.md).

## 3. Problemas confirmados no checkout

- `DeckService.GetDeckAsync`, rename, add e remove carregavam decks sem exigir a identidade do proprietário. `MatchRuntime.SelectDeckAsync` carregava um deck por GUID sem condição de dono.
- `LobbyController.Join` contava participantes antes de gravar, em operações separadas. `GameHub.JoinBattle`, `JoinGroup` e `RequestSync` aceitavam código de sala após a validação da sessão, sem verificar assento persistido. Um request podia materializar estado na memória sem partida válida.
- `GameConnections` difundia `RuntimeMatch` completo e `RequestSync` devolvia o mesmo tipo. Condições no markup escondiam imagens, mas nomes, IDs e ordem podiam continuar no payload.
- O POST de movimentação separava a remoção, a inserção e as flags em mutações distintas. A inserção podia sobrescrever um slot. Comandos do jogo ainda tinham superfícies HTTP separadas e usavam identificadores de alvo com validação limitada.
- `ImportCards` validava a sessão, sem política de operador. A mesa não tinha delegação, solicitações, visualização temporária ou log público.

## 4. Arquitetura anterior e atual

| Área | Antes | Agora |
| --- | --- | --- |
| Barreira relacional | Contexto scoped, busca de deck ou sala principalmente por identificador | `DeckService` filtra dono em cada caminho; `MatchSeats` controla a reserva e fornece roster verificado |
| Circuito Blazor | Forms HTML invocavam POSTs de duelo e o componente lia snapshots integrais | A página usa a conexão autenticada do servidor com o GameHub também para os comandos; continua no mesmo host e estilo de campo |
| Entrada de duelo | Join/Sync baseados no código e sessão | Sessão ativa, roster no banco e vínculo à conexão da conta. Uma conexão se associa a uma sala e uma conta ocupa somente seu assento |
| Runtime | Dicionário de partidas, métodos de mutação separados, publicação de modelo compartilhado | `MatchRuntime` mantém a coordenação; `DuelState` controla operações de cada partida sob um gate. Só o DTO `DuelView` é transportado |
| Operação de catálogo | Sessão autenticada | Política `CatalogOperator` com allowlist de GUIDs configurada pelo operador, vazia por padrão |

Os POSTs antigos sob `/battle/{code}/{operation}` respondem 410 para uma requisição autenticada com antiforgery válido. As páginas, o lobby e o duelo manual continuam nos fluxos do navegador. A verificação de autorização de recurso ocorre no ponto que conhece o dono, a sala ou o destinatário. [Autorização por recurso no ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/resourcebased?view=aspnetcore-10.0).

## 5. Modelo de autorização

**Decks.** O GUID do ator vem de claims/sessão. `IDeckService` exige ator e deck para leitura e mutação. Navegação e respostas de escrita tratam o ID de terceiros como indisponível. Seleção de deck repete a mesma verificação no runtime. Excluir decks não era uma funcionalidade existente.

**Assentos.** O lobby cria sala e assento do host em uma transação. O segundo assento é inserido por um único `INSERT … SELECT` parametrizado que testa existência, unicidade lógica do código, capacidade e identidade distinta no próprio statement de escrita serializado pelo SQLite. Repetir a entrada por membro já admitido é idempotente. Conhecer o código permite tentar **reservar uma vaga livre pelo lobby**. As operações do GameHub só aceitam um assento efetivamente registrado. Salas antigas com código ambíguo, membros inválidos ou listas inconsistentes são recusadas. Nenhum índice ou constraint foi introduzido em banco existente. As garantias de capacidade e duplicidade descritas valem para o caminho de escrita do aplicativo.

**Conexões.** O bearer interno e a revogação da Tarefa 02 permanecem. Join, Sync e Execute consultam o roster; o runtime revalida sessão e vínculo sob a trava. Uma nova conexão autenticada do mesmo usuário substitui apenas sua conexão anterior, encerra autorizações pendentes/ativas associadas a ela e mantém as cartas, o assento e o log. A emissão revalida sessão por conexão imediatamente antes da publicação. Grupos genéricos não são usados como autoridade de segurança. [Grupos e autorização no SignalR](https://learn.microsoft.com/en-us/aspnet/core/signalr/groups?view=aspnetcore-10.0).

**Catálogo.** Configure `Catalog__OperatorIds__0`, `Catalog__OperatorIds__1` e assim por diante, com os GUIDs previamente conferidos das contas operadoras. A lista é de configuração do servidor. Nenhum usuário ganha privilégios por se cadastrar. A política é verificada ao abrir a página e antes de importar/commitar. Alternativas futuras incluem papéis persistidos ou autorização gerida por um operador. O escopo atual não exige UI administrativa nem credenciais de sistema.

## 6. Fluxo das solicitações

```mermaid
sequenceDiagram
  participant A as Solicitante
  participant H as GameHub e runtime do duelo
  participant B as Participante afetado
  A->>H: Comando com sequência e referências opacas
  H->>H: Validar sessão, assento, ação e recursos
  alt Recursos próprios ou permissão geral do afetado
    H->>H: Aplicar a alteração e gerar evento público
    H-->>A: Projeção de A
    H-->>B: Projeção de B
  else Permissão individual necessária
    H-->>B: Solicitação pendente com resumo público
    B->>H: Aprovar ou recusar a solicitação
    H->>H: Consumir solicitação e validar versões e sessões
    H-->>A: Resultado e projeção autorizada
    H-->>B: Projeção de B e resultado
  end
```

Cada solicitação pertence ao agregado da partida. Tem GUID, solicitante, afetado, tipo, plano congelado e estado `Pending`, `Approved`, `Declined`, `Canceled` ou `Stale`. O cancelamento pendente cabe ao solicitante. Só o afetado decide; a aprovação consome o identificador antes da mutação e revalida versões, disponibilidade das cartas/zonas e sessão do solicitante. A sequência por assento impede reprocessar um pacote mesmo após reconectar. Intenções idênticas ainda pendentes compartilham uma solicitação. Uma alteração concorrente pode exigir emitir uma solicitação nova. Resumos públicos usam zonas, contagem e nomes dos participantes, sem nomes de cartas, marcações de catálogo ou detalhes privados.

## 7. Ciclo de vida das permissões

O checkbox do participante começa desmarcado, é controlado no servidor, atualiza os dois clientes sem recarga e dá consentimento somente às **novas ações aplicáveis sobre os recursos daquele participante**. Desmarcar volta a exigir aprovação para novas ações. Uma visualização já concedida continua limitada ao conjunto aprovado até um dos dois encerrar, o conjunto se tornar inválido, uma das sessões se desconectar/ser revogada, ou o duelo ser encerrado. O estado padrão é restaurado para a conta que perde a conexão. Vida do outro jogador nunca entra no fluxo de permissão. O encerramento manual fecha solicitações, autorizações e permissões, retém o log e bloqueia novos comandos de jogo. Ele não calcula vencedor.

As visualizações têm IDs próprios, criados no servidor no momento da autorização. Apagar o ID encerra a exposição. Não existe API que consulte uma autorização posteriormente por esse ID. Uma aprovação para mão/deck captura as cartas daquele momento, sem incluir automaticamente cartas adicionadas mais tarde. Mudanças nas cartas autorizadas encerram o acesso anterior. Informações que o jogador já viu não podem ser removidas da sua memória ou de capturas. Mensagens que já estavam em trânsito no momento do encerramento não são recuperadas; a próxima revisão remove a projeção temporária.

## 8. Privacidade dos snapshots

`DuelState.Project` constrói DTOs separados para `Self` e `Opponent`. `GameConnections.SendAsync` aceita exclusivamente `DuelView` e envia para uma conexão. `RequestSync` passa pela mesma projeção e os mesmos controles. O cliente ignora revisões antigas; o servidor distribui as revisões sob o gate por partida, inclusive durante reconexão. Nenhum método público do GameHub devolve o estado interno, uma entidade de catálogo ou dados brutos de uma zona.

O dono recebe os detalhes das suas próprias cartas. O adversário recebe detalhes somente para cartas públicas, como campo aberto e cemitério revelado, ou para o conjunto exato de uma visualização autorizada. Cartas ocultas usam uma referência opaca diferente da referência do dono; os seletores ocultos de mão e deck são ordenados pela referência aleatória, independentemente da ordem real. Referências são renovadas ao movimentar, embaralhar ou alterar o estado da carta; uma revelação passada não oferece uma chave permanente para uma carta escondida depois. `CardDetails` exclui GUIDs do catálogo. As visualizações do deck são apresentadas em ordem de referência opaca, sem a ordem real. Apenas quem solicitou recebe `CardDetails` de uma visualização. O outro vê estado e botão de encerramento. O log e erros não carregam o conteúdo privado autorizado.

## 9. Log do duelo

`DuelState` gera eventos com número crescente, horário UTC, número de assento, nickname público e mensagem. Registra ações concluídas, sorteios, alterações de vida próprias, consentimentos, solicitações e seus resultados, visualizações temporárias e encerramento. A compra tem quantidade pública, e movimentos podem registrar a zona e se a carta foi colocada para baixo. Até cartas já públicas podem ter identidade omitida por decisão de consistência. Ações rejeitadas não criam eventos de sucesso. Seleção de UI, leitura de cartas próprias ou públicas e sincronização não produzem eventos. Aplicação e registro ocorrem sob o mesmo gate do duelo. Não há endpoint para editar ou remover log.

`DuelLog.razor` usa o nome e a cor de cada participante, mostra horário e mantém a área rolável. `duel-log.js` acompanha o final enquanto o leitor estiver no fim, preservando a posição quando ele rola para o histórico. A projeção inclui a mesma sequência de eventos em ambos os lados e após reentrada no mesmo processo. O log não é gravado no SQLite. Reiniciar o processo encerra o estado em memória, incluindo histórico e permissões.

## 10. Arquivos principais

| Caminho | Alteração |
| --- | --- |
| `YuGiOh-Unrestricted.Core/Models/DuelProtocol.cs`, `Models/Runtime.cs` | Contrato de comando, resultado, eventos e projeções; enums de zonas existentes preservados |
| `YuGiOh-Unrestricted.Infrastructure/Security/MatchSeats.cs` | Tratamento de código, reserva de vagas e leitura de roster autorizado |
| `YuGiOh-Unrestricted.Infrastructure/Services/{Interfaces/IDeckService,Implementations/DeckService}.cs` | Consultas e mutações dependem do dono |
| `YuGiOh-Unrestricted.Hubs/{GameHub,GameConnections}.cs` | Entrada autenticada, vínculo a assento, emissão apenas de projeções |
| `YuGiOh-Unrestricted.Hubs/Runtime/{MatchRuntime,DuelBoard,DuelState}.cs` | Coordenação por partida, cartas/zonas internas, planos de permissão, log e mutações técnicas |
| `YuGiOh-Unrestricted/{Program.cs,Controllers/LobbyController.cs,Security/AuthenticationSetup.cs}` | Fechamento dos POSTs antigos, comandos HTTP restantes protegidos, lobby transacional e política do catálogo |
| `YuGiOh-Unrestricted/{App.razor,_Imports.razor,Pages/_Host.cshtml}` | Mensagem de acesso, wiring de eventos e script de rolagem |
| `YuGiOh-Unrestricted/Pages/{Battle,DuelParticipant,DuelLog,DeckBuilder,ImportCards}.razor` | Ajustes de interface e checagens de identidade/recurso |
| `YuGiOh-Unrestricted/wwwroot/{css/site.css,js/duel-log.js}` | Estilo restrito aos painéis novos e rolagem do log |
| `YuGiOh-Unrestricted.Tests/Integration/` | Adaptações de contratos antigos e casos de propriedade, participação, permissões, privacidade e log |

Nenhuma dependência, imagem, carta, texto proprietário de terceiros ou migration foi adicionada. A aplicação continua usando o provedor SQLite da Tarefa 01.

## 11. Matriz de ações e permissões

| Ação | Sobre o próprio recurso | Sobre recurso adversário |
| --- | --- | --- |
| Selecionar deck para preparar | Apenas do proprietário antes do início | Recusada |
| Ready | Próprio, com deck carregado e sem duelo iniciado | Recusada |
| Consultar detalhes públicos ou próprios | Leitura de projeção, sem evento | Leitura apenas quando publicamente visível, sem evento |
| Visualizar cartas ocultas | Própria por projeção, sem solicitação | Conjunto de uma, múltiplas ou todas as cartas de mão/deck; carta oculta de campo/cemitério via seleção; exige consentimento |
| Mover para mão/deck/cemitério/campo | Executa com origem e destino válidos. Slot ocupado é recusado antes da remoção | Requer consentimento quando o adversário controla a origem ou o destino |
| Comprar, embaralhar | Executa sobre a própria zona existente | Requer consentimento do dono afetado |
| Virar, revelar ou alterar posição | Executa sobre carta presente | Requer consentimento do dono da zona |
| Inserir no topo/meio/fundo | Posição técnica dentro de uma movimentação | Mesma regra de consentimento do movimento |
| Alterar LP | Apenas o ator, dentro da representação inteira | Recusa absoluta mesmo com permissão geral |
| Dado e moeda | Qualquer participante durante o duelo, resultado compartilhado | Sem recurso privado afetado |
| Aprovar/recusar, cancelar, encerrar visualização | A decisão cabe ao afetado. O solicitante pode cancelar pendência. Qualquer dos dois pode encerrar visualização ativa | Identidade obtida da sessão em todas as operações |
| Encerrar duelo | Qualquer participante, com confirmação na UI | Encerra consentimentos e comandos de ambos; preserva histórico e não declara vitória |

Banimento, marcador, ordenação arbitrária da pilha, fase/turno acionáveis, invocações ou efeitos com semântica de regras não eram sistemas do simulador atual e não foram criados. Invocar ou descartar manualmente é uma movimentação técnica entre as zonas disponíveis.

## 12. Testes anteriores e novos

Os 48 testes da referência foram preservados. Testes de `DeckService` passaram a indicar o ator junto com o recurso. Os testes de POST do duelo foram ajustados para a retirada do contrato HTTP, verificando que a rota antiga não muta nem redireciona. Os casos de autenticação do GameHub passaram a usar uma sala persistida e a projeção por destinatário, mantendo verificações de sessão expirada/revogada e rejeição de autoria fornecida pelo cliente.

Foram adicionados 14 casos. `ResourceAuthorizationTests` cobre propriedade por HTTP e todos os POSTs de edição, reserva disputada no SQLite e permissão de operador. `DuelPermissionsTests` cobre terceiro autenticado, deck alheio, consentimentos independentes, LP, decisão pelo ator incorreto, reenvio, aprovações concorrentes, recusa, cancelamento, plano obsoleto e movimentação atômica. `DuelPrivacyTests` examina mensagens SignalR recebidas e sincronização por conexão, separa DTOs de autor/afetado, trata carta única, seleção múltipla e zonas inteiras, impede reuso após término, desconexão e fechamento de partida, e prova igualdade, ordem e idempotência do log. Os testes usam SQLite temporário e contas/cartas sintéticas. O cliente .NET de integração usa LongPolling, e a validação no Edge exercita o host de desenvolvimento.

## 13. Compilação e verificações locais

| Comando | Resultado |
| --- | --- |
| `dotnet restore YuGiOh-Unrestricted.sln -p:NuGetAuditMode=all` | Saída 0 |
| `dotnet build YuGiOh-Unrestricted.sln -c Debug --no-restore` | Saída 0, zero avisos de compilação e zero erros |
| `dotnet build YuGiOh-Unrestricted.sln -c Release --no-restore` | Saída 0, zero avisos de compilação e zero erros |
| `dotnet test --solution YuGiOh-Unrestricted.sln -c Debug --no-build --no-restore` | 62 aprovados, zero falhas e zero ignorados |
| `dotnet test --solution YuGiOh-Unrestricted.sln -c Release --no-build --no-restore` | 62 aprovados, zero falhas e zero ignorados |
| `dotnet ef migrations has-pending-model-changes --project YuGiOh-Unrestricted.Infrastructure --startup-project YuGiOh-Unrestricted --no-build` | Sem mudanças pendentes |
| `dotnet ef database update --project YuGiOh-Unrestricted.Infrastructure --startup-project YuGiOh-Unrestricted --no-build --connection <SQLite-sintético>` | Banco de navegador criado pelas migrations existentes |
| `git diff --check` | Sem erros de whitespace |

O aviso operacional da migration histórica `AddMatchPlayers` em banco vazio continua documentado nas tarefas anteriores e é distinto dos avisos de compilação. A Tarefa 03 não modificou o schema nem o snapshot do EF.

## 14. Auditoria de dependências

`dotnet list YuGiOh-Unrestricted.sln package --vulnerable --include-transitive --format json --no-restore` consultou o NuGet e não reportou advisories nos cinco projetos. Os arquivos de projeto, os pacotes e o workflow da Tarefa 01 não foram alterados. A consulta avalia o grafo restaurado e o feed disponível no momento da execução.

## 15. Validação no navegador

Microsoft Edge em loopback, host .NET 10 em `Development`, SQLite temporário criado pelas migrations, contas/cartas sintéticas e contextos com armazenamentos separados para dois jogadores e um terceiro usuário. A rodada principal e a repetição dirigida cobriram os cenários abaixo com o mesmo binário. Uma primeira rodada motivou desabilitar os botões de comando enquanto há envio ativo. Na rodada principal com o ajuste, a automação tentou clicar num slot antes do Blazor renderizar seu botão. A repetição aguardou o controle ficar disponível e conferiu as mudanças em ambos os clientes.

| Cenário | Evidência observada |
| --- | --- |
| Página inicial, cadastro e login | Operador entrou, segundo jogador e terceiro se cadastraram e entraram. Tela de login abriu também em viewport móvel |
| Catálogo | Operador configurado importou uma carta sintética, e o segundo jogador recebeu a mensagem de acesso indisponível |
| Decks | Dois jogadores criaram decks. Busca, detalhe, adição e remoção de cópia apareceram nas respectivas páginas |
| Lobby e preparação | Host criou a sala, convidado entrou, os dois selecionaram decks e marcaram `Ready`; a mesa abriu para ambos |
| Acesso de terceiro | O terceiro autenticado recebeu a mensagem de partida indisponível ao abrir a URL e HTTP 409 ao tentar entrar na sala cheia pelo lobby |
| Solicitação e decisões | Pedido de visualização da mão chegou ao afetado. Recusa, cancelamento e aprovação refletiram nos dois lados |
| Consentimento geral | Marcado de um lado, aplicou visualização imediatamente. Desmarcado, voltou a criar solicitação na mesma página |
| Visualização temporária | Testados mão inteira e seleção de duas cartas do deck. Só o solicitante viu conteúdo. Tanto o solicitante quanto o afetado encerraram visualizações em cenários separados |
| Vida e ações | Apenas a área própria apresentou controle de vida e a alteração refletiu no outro cliente. Embaralhar, comprar, mover para o campo e enviar ao cemitério apareceram no log dos dois jogadores. Os resultados de dado e moeda apareceram no duelo |
| Log | Os dois contextos exibiram texto igual, sem a identidade da carta privada. O painel acompanhou novos eventos quando estava no fim e preservou a posição após subir no histórico |
| Reentrada e fechamento | Ao reabrir a URL da partida, o jogador recuperou campo e histórico. O fim manual e seu registro apareceram no outro cliente |

A rejeição no servidor de uma alteração direta da vida adversária foi verificada pelo teste de integração, com consentimento geral ativo. No navegador foi conferida a ausência do controle adversário. A reentrada no navegador foi exercitada por navegação, e o teste SignalR cobre a substituição de conexão com visualização ativa. Queda abrupta de rede ficou sem ensaio no navegador. Os únicos erros observados no console foram o pedido de `/favicon.ico` sem arquivo correspondente e a resposta 409 esperada no cenário de sala cheia.

## 16. Matriz de resolução dos problemas da auditoria

| ID | Estado | Evidência ou limite |
| --- | --- | --- |
| I03 | RESOLVIDO | Consulta/mutação por dono e seleção de deck filtrada. A tela e os POSTs rejeitam acesso autenticado de terceiros |
| I04 | RESOLVIDO | Assento SQLite, rejeição de terceiros, autoria por conexão autenticada, controle de intervenções e vida restrita ao dono |
| I05 | RESOLVIDO | Projeções por conexão, referências opacas não ordenadas pelo deck e ausência de dados de catálogo/zonas ocultas sem consentimento, inclusive ao sincronizar |
| I08 | RESOLVIDO | Movimento, mudança de flags e evento são atômicos no agregado; ocupação inválida não remove cartas |
| I09 | RESOLVIDO | Mutação, aprovação e preparação de payload serializadas por partida; revisões ignoram updates antigos e comandos têm sequência própria |
| I11 | PARCIALMENTE RESOLVIDO | Criação do runtime exige roster e não há permissões órfãs após sair. Histórico e estado duram o processo; sem descarte por idade nem operação distribuída |
| I16 | PARCIALMENTE RESOLVIDO | Escrita pela aplicação reserva assento atomicamente; integridade histórica fora do fluxo e constraints físicas adicionais não foram alteradas |
| I24 | PARCIALMENTE RESOLVIDO | 62 casos passam, incluindo cobertura de tráfego SignalR. Falha abrupta, carga e implantações reais seguem sem verificação |
| I34 | RESOLVIDO | Operadores são configurados por GUID; sessão comum é insuficiente e o callback revalida a política |

## 17. Pendências e limitações

- A vida útil do log e do tabuleiro é local ao processo. Não há persistência histórica, restauração após reinício ou sincronização entre instâncias. Agregados sem conexões ainda podem ocupar memória para preservar reentrada e histórico no processo. Finalizar o duelo fecha ações e concessões, mas não apaga registros.
- O runtime guarda sequência e revisões em memória, com uma conexão ativa por assento. Duas abas da mesma conta podem redirecionar a conexão ativa para a última aba; nenhuma aba assume o assento de outra conta. O envio por conexão tem timeout local para isolar transportes indisponíveis.
- A reserva controla capacidade e identidade pelo caminho da aplicação. A correção retroativa de salas legadas inconsistentes e constraints adicionais de banco ficaram fora do escopo. A criação mantém o código de convite existente, sem novo sistema de convites.
- A proteção interrompe novas projeções autorizadas após encerramento. Não recolhe conteúdo já visto, baixado ou em trânsito. O role de catálogo é administrativo por configuração, sem gestão de papéis na interface.
- Nenhuma engine automática, manutenção geral de catálogo, regra de manche, motor de efeitos, marcador, banimento, ou validação de vitória foi adicionada. Esses itens não são funcionalidades existentes que a tarefa precise completar.

## 18. Critérios de aceitação e evidências

| Critério | Estado | Evidência |
| --- | --- | --- |
| Consultar, renomear e editar deck próprio | ATENDIDO | `DeckServiceTests`, `ResourceAuthorizationTests` e edição no Edge |
| Bloquear leitura e edição do deck alheio | ATENDIDO | Filtro central por dono e testes de página/formulários com terceiro autenticado |
| Selecionar só deck próprio para o duelo | ATENDIDO | Seleção negativa e positiva via SignalR e início no Edge |
| Somente membros acessam estado e executam comandos | ATENDIDO | Roster obrigatório em Join, Sync e Execute; teste de terceiro e tentativa de entrada no Edge |
| Autoria e assento vêm da sessão | ATENDIDO | Testes de autoria, sessão revogada/expirada e reentrada com a mesma conta |
| Reservar dois assentos com concorrência e entrada idempotente | ATENDIDO | `ConcurrentSeatReservationsAllowOneWinnerAndRetryDoesNotCreateADuplicate` em SQLite |
| Consentimento geral inicialmente desmarcado, independente e revogável | ATENDIDO | `GeneralPermissionsAreIndependentAndCanBeRevokedWithoutGivingAccessToLife` e checkbox no Edge |
| Ações sobre recursos do adversário exigem consentimento por padrão | ATENDIDO | Solicitação de compra aguarda resposta no teste. Solicitação de visualização aguarda decisão no Edge |
| Ações abrangidas pelo consentimento geral são imediatas | ATENDIDO | Compra no teste e abertura de visualização sem pedido no Edge |
| Aprovação e recusa exclusivas do afetado, cancelamento pelo solicitante | ATENDIDO | Testes de ator incorreto e estado terminal. Botões e feedback verificados no Edge |
| Impedir reuso, duplicação e execução de versão obsoleta | ATENDIDO | Reenvio com a mesma sequência, aprovações concorrentes, pedido duplicado e mudança de zona nos testes |
| Preservar cartas quando houver movimento inválido | ATENDIDO | `OccupiedSlotAndInvalidDestinationNeverRemoveCards` verifica ocupação e destino inválidos |
| Impedir alteração de vida adversária mesmo sob consentimento geral | ATENDIDO | Comando direto rejeitado na integração. No Edge só a área própria apresentou controle de edição |
| Solicitar acesso a uma, múltiplas ou todas as cartas da mão/deck | ATENDIDO | Testes de seleção, zonas inteiras e conjunto exato. Edge abriu mão inteira e deck com seleção múltipla |
| Encerrar visualização por qualquer participante, impedir reuso e nova inclusão automática | ATENDIDO | Testes de fim por ambos, conjunto congelado, reuso e fim da partida. Encerramento pelos dois lados no Edge |
| Reconectar sem recuperar visualizações privadas antigas | ATENDIDO | Teste SignalR de troca de conexão com visualização ativa e reentrada no Edge |
| Projetar sync inicial, atualizações e resync sem vazar cartas ou ordem oculta | ATENDIDO | Verificações dos DTOs e mensagens recebidas, referências sem dados de catálogo e ordenação opaca |
| Log público ordenado, sincronizado e sem duplicatas | ATENDIDO | Testes de ações, consulta privada, rejeição, reenvio e reentrada. Igualdade do texto no Edge |
| Exibir autor, hora e permitir seguir o fim ou consultar o histórico | ATENDIDO | `DuelLog.razor` por assento e hora. Edge verificou rolagem automática e posição preservada |
| Restringir manutenção do catálogo a operadores explícitos | ATENDIDO | Política vazia por padrão, teste de autorização e importação sintética verificada no Edge |
| Preservar os fluxos, estilo e decisões manuais dos jogadores | ATENDIDO | Cadastro, decks, lobby, preparação, mesa e fim exercitados. Matriz de ações mantém o escopo existente |
| Executar restore, builds, testes, auditoria, migrations, Git e integridade dos dados | ATENDIDO | Resultados nas seções 13, 14 e 19 |
| Recobrir quedas abruptas, ambiente de carga e múltiplas instâncias | NÃO VERIFICADO | Cenários complementares do I24 fora da validação funcional desta entrega |

## 19. Estado final do Git e integridade

Branch `Codex`, mesmo commit da abertura e conteúdo do índice igual à listagem inicial. Alterações desta tarefa estão no working tree e os novos arquivos permanecem não rastreados. Nenhum commit, push ou checkout foi realizado. O diff preserva migrations, snapshot, dependências, configurações originais e ativos de imagem. A comparação dos hashes SHA-256 de `game.db`, `game.db-wal` e `game.db-shm` antes e depois confirmou a integridade dos três arquivos originais. Os bancos de testes e de navegador são temporários.

## 20. Conclusão

A revisão de segurança acompanhou os dados da sessão e do SQLite até o cliente. Ela confirmou que estado inicial, atualizações, sincronização e log usam projeções específicas e incluiu a cobertura de cartas viradas para baixo no cemitério. A revisão funcional examinou aprovações, duplicatas, reentrada e concorrência de disco. Ela motivou a validação de consentimento pendente e o ajuste de botões durante um envio, seguido de repetição no Edge. A revisão arquitetural conferiu a desativação dos POSTs antigos, o limite entre persistência e runtime e o modelo EF sem alterações. Na última conferência, a escrita de pontos de vida passou a preceder a criação do evento sob a mesma trava. Builds e testes em Debug e Release foram executados novamente após esse ajuste interno.

Os critérios obrigatórios da Tarefa 03 foram atendidos pelo conjunto de verificações locais e de integração. A evolução total da suíte foi de 48 para 62 testes aprovados. O estado de duelo e seu histórico continuam vinculados ao processo. As limitações de ciclo de vida, integridade legada e cobertura de ambiente distribuído estão discriminadas na matriz da auditoria.
