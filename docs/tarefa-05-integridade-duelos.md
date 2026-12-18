# Tarefa 05 · Integridade dos duelos e consistência do estado de jogo

## 1. Resumo executivo

O servidor captura uma composição válida antes de preparar o duelo, cria uma instância distinta para cada cópia e conserva essas instâncias até o encerramento. Compra e movimentação verificam a origem, o destino e o slot antes de retirar a carta. As permissões e visualizações vinculadas aos recursos acompanham as alterações do tabuleiro. Cada comando aceito ou rejeitado é processado sob a trava da partida, e o cliente recebe uma projeção específica da revisão final.

## 2. Estado inicial

Branch `Codex` no commit `14e9b9b` (`Codex 04`), em alinhamento com `origin/Codex`, com working tree e índice limpos. A suíte inicial em Debug passou com 81 testes, zero falhas e zero ignorados. O checkout usa SDK 10.0.405, ASP.NET Core 10.0.16, Blazor Server, SignalR, EF Core 10.0.16 e SQLite.

A revisão cruzou o inventário e os riscos da auditoria original com os contratos e o código após as quatro etapas anteriores. [Auditoria original](../../YuGiOh-Unrestricted_Audit_V1/00_INDEX.md) · [Tarefa 01](tarefa-01-modernizacao.md) · [Tarefa 02](tarefa-02-autenticacao-seguranca.md) · [Tarefa 03](tarefa-03-autorizacao-permissoes-privacidade.md) · [Tarefa 04](tarefa-04-integridade-banco-dados.md).

## 3. Problemas confirmados

- A seleção passava a composição armazenada diretamente para `Enumerable.Range`. O novo schema aceitava contagens tecnicamente válidas superiores aos limites do produto. A troca do deck de preparação limpava o anterior antes de concluir a expansão, e um carregamento sem a carta de catálogo podia falhar ou não representar a composição inteira.
- O objeto de runtime já distinguia cópias e executava ações sob uma trava. A identidade estável e o assento de origem ficavam implícitos no objeto. As zonas expunham listas mutáveis e operações de inserção e remoção separadas. A checagem de slot ocupado feita na Tarefa 03 já evitava a sobrescrita original.
- O contrato misturava identificação, destino, flags, quantidade implícita e outros campos. Índices inválidos em listas eram ignorados, e alterações de posição ou exposição podiam ser aceitas em zonas nas quais os valores ficavam sem efeito.
- O embaralhamento manual recusava decks vazios e unitários. Uma compra em deck vazio recebia a mesma mensagem de destino inválido. A quantidade recebida no contrato não podia ser validada explicitamente.
- A compra guardava a versão do deck, mas não a da mão que receberia a carta. Pedidos obsoletos podiam continuar aparentando estar pendentes até uma tentativa de aprovação. Uma movimentação dentro da própria mão ou cemitério reaplicava os estados de entrada da zona e podia alterar visibilidade sem intenção.
- Uma mudança de roster durante sincronização podia entrar na projeção com a revisão anterior. A exceção de transporte não tratada podia chegar ao chamador depois que a ação já havia sido aplicada, sem que isso significasse rollback.

## 4. Modelo de estado do duelo

| Estrutura | Responsabilidade |
| --- | --- |
| `Matches`, `MatchPlayers` e `MatchRoster` | Código e identidade da sala, usuários admitidos e números de assento vindos do SQLite. `GameHub` resolve sessão e associação antes de chamar o runtime |
| `MatchRuntime` | Coordena um `DuelState` por sala, vínculo da conexão ao assento, trava por sala, execução, sincronização e distribuição |
| `DuelState` | Fase, revisão, participantes, moeda, dado, solicitações, visualizações e log. Único caminho para mutações de comandos |
| `DuelSeat` | Número persistido do assento, conta, conexão atual, nickname, próximo número de sequência, vida, deck escolhido, `Ready`, consentimento geral e zonas controladas pelo participante |
| `DuelZone` | Deck, mão e cemitério são listas ordenadas. Monstros e magias/armadilhas têm cinco slots cada. A zona de campo tem um slot. Slot livre tem valor nulo. Cada zona mantém revisão própria |
| `DuelCard` | Cópia individual com identidade estável, ID interno de catálogo, assento de origem, detalhes e flags de posição/visibilidade. Duas referências opacas renováveis são independentes dessa identidade |
| `DuelPlan` e `DuelPermission` | Ator, participante afetado, origem, destino, instâncias selecionadas, revisões e referências congeladas. Os estados são pendente, aprovada, recusada, cancelada e obsoleta |
| `SharedView`, `DuelPlayerView`, `DuelView` | Projeções de visualização temporária, zonas e estado público por destinatário. O DTO preserva `Started` e `Finished` para os clientes existentes |
| `DuelLogEntry` | Número monotônico, horário UTC, número e nome público do assento e mensagem pública |

## 5. Invariantes técnicos estabelecidos

Depois do início, adquirir, mover, mostrar, reposicionar e embaralhar conservam o conjunto de triplas `(InstanceId, CatalogId, OriginSeat)`. Cada instância ocupa exatamente uma entrada de zona. Slots têm comprimento fixo e um único ocupante. Listas não têm posições nulas. Referências opacas não repetem a identidade de outra instância. A pilha permanece oculta para o adversário por padrão.

O servidor valida o assento atual e as duas zonas pertinentes. Autorizações pendentes só são executáveis enquanto o plano continua válido. Ao encerrar, pedidos ativos e visualizações deixam de existir como concessões reutilizáveis. A projeção reflete um estado coerente, e o mesmo número de evento identifica o mesmo registro em ambas as perspectivas. `DuelInvariants` verifica conservação, ocupação, identidade, visibilidade, permissões, projeções e histórico nos testes. O runtime usa verificações locais no momento da operação.

## 6. Identidade das instâncias das cartas

`Cards.Id` é o GUID interno de catálogo. `Cards.CardId` é um identificador externo quando positivo. `DeckCards.Id` identifica a linha de composição, e seu `CardId` referencia `Cards.Id`. Ao carregar a composição, cada cópia recebe `InstanceId` próprio e mantém o `CatalogId` e o `OriginSeat` durante o duelo. Nenhum desses três valores é serializado no DTO de carta.

O comando usa a referência opaca da perspectiva do ator. Uma carta pública usa a referência visível, e uma carta adversária oculta usa a referência cega. A busca resolve apenas os recursos da sala autenticada. A mesma instância é movimentada pelo servidor, com referências novas depois de movimento, mudança de flags ou embaralhamento. Valores externos, de outra partida ou de uma revisão já invalidada não localizam uma instância atual.

## 7. Inicialização e ciclo de vida funcional

Na fase `Preparing`, cada assento pode selecionar seu deck e marcar `Ready`. A seleção só substitui a preparação anterior depois de validar e expandir integralmente o novo deck. Uma seleção válida redefine o `Ready` do próprio jogador. Com dois assentos conectados e preparados, o servidor monta as duas ordens de embaralhamento e as novas referências antes de aplicar a transição para `Active`. `Ready` repetido e sincronização não reembaralham o deck.

Em `Active`, as ações controlam o tabuleiro e os recursos do duelo. `EndDuel` aplica a transição manual para `Finished`, encerra autorizações e conserva histórico e cartas para a projeção final. Um novo encerramento ou mutação falha sem repetir o evento. Nenhuma condição de vitória ou derrota é avaliada pelo servidor.

## 8. Política de carregamento e expansão dos decks

`GetDeckForDuelAsync` seleciona um deck do próprio usuário e usa uma única consulta com junções externas para obter as linhas de composição e seus vínculos de catálogo. O máximo de 51 linhas materializadas é suficiente para detectar uma composição maior que o limite de 50, pois toda linha válida tem pelo menos uma cópia. Uma linha excedente é motivo de rejeitar toda a seleção. Um vínculo de catálogo ausente mantém a linha visível para validação e causa rejeição. Deck inexistente, vazio, de terceiro, com referências divergentes ou composição inválida recebe feedback controlado. A soma usa `long` e é conferida antes de gerar instâncias.

A composição aprovada no comando `SelectDeck` fica congelada na memória daquele duelo. Renomear, editar ou excluir o deck no SQLite depois da seleção não altera essa cópia. É possível selecionar novamente um deck válido durante a preparação. Se a nova tentativa falhar, o deck já preparado e sua prontidão permanecem disponíveis. Depois do início novas seleções são recusadas.

Os limites herdados são três decks por usuário no serviço de criação, 50 cartas por deck e três cópias por carta. Os limites de composição já aplicados pelo editor passam a ser conferidos no carregamento do duelo. Dados legados acima deles recebem um erro recuperável e precisam ser ajustados no deck escolhido. Nenhuma cópia é descartada silenciosamente no carregamento.

## 9. Conservação das cartas

Comprar desloca a instância do topo para a mão. Movimentar usa a instância localizada e nunca constrói uma nova carta de catálogo. Mudanças de posição e exposição renovam referências e preservam identidade e zona. Embaralhar permuta a mesma lista de instâncias. A soma de instâncias dos dois participantes é constante durante `Active` e `Finished`, inclusive quando muda a distribuição entre os lados.

Entre zonas, as flags são definidas pela apresentação do destino, como privado na mão, oculto no deck e público no cemitério na entrada. Deslocamentos dentro da mesma lista preservam as flags daquela carta. Em slots de campo, as flags de face e defesa vêm da escolha explícita de colocação. Nem o catálogo nem o assento de origem são alterados.

## 10. Movimentações e atomicidade

`DuelZone.TryMoveTo` resolve a posição exata na lista de origem, valida inserção, capacidade do slot, duplicidade no destino e posição da pilha. Calcula o índice da lista após a remoção, prepara as novas referências e reserva capacidade da lista de destino antes de aplicar. A execução sob o gate da partida move, aplica flags, atualiza revisões, registra a ação e invalida acessos afetados. Destino ocupado, slot negativo ou fora dos limites, zona inexistente, referência vencida ou origem ausente deixam a disposição anterior. Não há troca automática nem sobrescrita de slot.

O controlador corrente da carta é o assento da zona onde ela está. Numa transferência entre lados, o outro jogador precisa consentir quando controla a origem ou o destino. O assento de origem da instância permanece imutável e não decide automaticamente o retorno de uma carta. O novo controlador recebe sua projeção de dono após o movimento autorizado. O outro recebe somente o que a visibilidade do novo destino permite.

## 11. Compra e embaralhamento

O protocolo mantém compra de uma carta por comando e `Quantity` tem padrão 1 quando omitido. Valores zero, negativos ou acima de 1 são rejeitados antes da mutação. A tentativa em deck vazio tem uma mensagem específica e não cria carta, evento de compra ou derrota. Para compra adversária, o plano vincula a carta do topo, a revisão da pilha e a revisão da mão de destino. A opção de comprar novamente segue o controle manual dos jogadores.

O embaralhamento é executado no servidor e mantém o conjunto anterior de instâncias. Deck vazio aceita a operação sem criar carta. Deck unitário recebe uma nova referência. Em decks maiores o resultado pode repetir por acaso a ordem anterior e ainda é válido. A perspectiva do adversário continua ordenada por referência cega, sem informar a ordem da pilha. A inserção no topo usa zero, no meio usa a metade inteira do tamanho após a remoção e no fundo usa o final da lista.

## 12. Posição e visibilidade

Posição de ataque/defesa é uma flag dos slots do campo. `Flip` altera a exposição no campo e no cemitério. Na mão, `Flip` equivale à exposição manual, e `Reveal` também está disponível. O deck permanece oculto e não aceita `Flip`, `Position` ou `Reveal`. Os controles da mesa apresentam ações que têm representação nas respectivas zonas. O servidor rejeita estados fora desse contrato sem avaliar o tipo de carta, as regras de invocação ou a fase de jogo.

A visibilidade pública e as faces dos slots derivam das flags atuais. Rotacionar a referência encerra acesso à versão anterior. Mover, ocultar, virar ou alterar uma instância incluída em uma visualização temporária invalida aquele conjunto. Cartas reveladas e suas identidades privadas não são acrescentadas ao log.

## 13. Pontos de vida, moedas e dados

Cada assento começa com 8000. Somente o próprio participante pode aplicar um delta não nulo. A soma usa `long` e o resultado precisa caber em `Int32`, inclusive valores negativos válidos. O servidor atualiza a vida e registra valor anterior e posterior. Nenhuma autorização geral estende esse controle ao adversário.

`Coin` produz `Heads` ou `Tails`. `Dice` produz um inteiro de 1 a 6. O servidor gera e guarda o resultado sob a mesma trava e inclui o valor no evento. Um reenvio da mesma sequência não altera o resultado nem acrescenta registro. Duas operações novas podem ter resultados numéricos iguais por sorteio.

## 14. Validação dos comandos

`DuelCommandRules` valida enum de ação, zona e posição de pilha, referência obrigatória, assento, quantidade, slot, flags e combinação de parâmetros por operação. Seleções de cartas temporárias exigem referências únicas, não vazias e limitadas ao máximo total de cartas dos dois lados. Estados de fase, origem, destino e consentimento são conferidos no agregado. `GameHub` mantém a validação de sessão e vínculo e responde de forma controlada a comando ausente. O serializador SignalR continua responsável por tipos incompatíveis com o DTO.

O número esperado dos comandos é por assento. Uma chamada com a sequência atual consome o número mesmo se rejeitada, permitindo ao cliente seguir com o número retornado. Repetições e sequências fora de ordem não executam a operação. Não há um segundo contrato de mutação, e as proteções HTTP anteriores permanecem aplicáveis.

## 15. Permissões e visualizações temporárias

A regra da Tarefa 03 continua valendo. Um recurso adversário exige consentimento daquele controlador, individual ou geral. A aprovação é específica, revalida as revisões e as referências do plano e consome o pedido no mesmo gate em que a ação é aplicada. Solicitações que perdem a origem, o destino ou a versão necessária são marcadas como obsoletas assim que uma mutação as invalida. Tentativas de aprovar um pedido antigo não afetam o tabuleiro.

A visualização engloba somente as instâncias congeladas para o solicitante. Alteração em uma carta do conjunto encerra o acesso. Uma carta nova ou uma alteração fora do conjunto não amplia o que foi aprovado. Ambos podem encerrar a visualização. Revogar consentimento geral volta a exigir autorização para novas ações e mantém uma visualização já concedida até seu encerramento conforme a Tarefa 03.

## 16. Consistência do log e projeções

O sucesso entra no histórico depois da mutação. Cancelamento, recusa, obsolescência e encerramento de visualização têm eventos públicos distintos. As mensagens descrevem a operação, as zonas, o participante e, quando pertinente, posição pública, contagem ou vida. O log não serializa detalhes das cartas ocultas. As duas perspectivas compartilham a mesma sequência pública, enquanto mãos, pilhas e visualizações são filtradas individualmente.

O runtime incrementa a revisão após o comando e também registra uma revisão quando o roster muda. A distribuição usa o mesmo estado protegido pelo gate. Falha esperada de envio não desfaz cartas, sequência ou histórico já confirmados. A conexão indisponível segue o tratamento existente, e a revisão posterior continua a partir do estado confirmado.

## 17. Matriz de operações e invariantes

| Operação | Pré-condição técnica | Instâncias e visibilidade | Registro |
| --- | --- | --- | --- |
| Selecionar deck | Preparação, propriedade e composição válida | Uma instância por cópia na preparação | Sem evento de carta |
| `Ready` | Preparação válida e assento ainda não pronto | Início único com as duas ordens preparadas | Um evento de início |
| Compra | Pilha de origem existente com uma carta disponível e permissão aplicável | Carta entra na mão, privada por padrão | Contagem pública |
| Movimento entre zonas ou slots | Origem vigente, destino e slot válidos, consentimento necessário | Identidade e origem estáveis, referência nova, flags segundo o destino | Zonas e colocação pública |
| Embaralhar / posicionar no deck | Pilha existente ou movimento válido para pilha | Conservação e ordem privada | Operação, sem lista de cartas |
| Virar, revelar, posicionar | Estado representável na zona e permissão aplicável | Identidade estável e referências renovadas | Operação pública |
| Vida, dado e moeda | Ativo, vida própria no intervalo ou sorteio do servidor | Sem alteração de cartas | Valor real e autor |
| Autorizar, recusar, cancelar, visualizar | Plano e participantes aplicáveis | Somente o conjunto congelado pode ficar visível | Status público sem conteúdo |
| Encerrar | Duelo ativo | Cartas preservadas e concessões fechadas | Um evento de fim |
| Rejeição / reenvio | Entrada inválida, obsoleta ou sequência discordante | Nenhuma mutação de jogo | Sem registro falso de sucesso |

## 18. Arquivos criados e modificados

| Caminho | Alteração |
| --- | --- |
| `YuGiOh-Unrestricted.Core/Models/{DuelProtocol,Runtime}.cs`, `YuGiOh-Unrestricted.Core/Services/DeckRules.cs` | Quantidade explícita compatível com compra unitária, geometria de zonas e soma segura |
| `YuGiOh-Unrestricted.Infrastructure/Services/{Implementations/DeckService,Interfaces/IDeckService}.cs` | Leitura única, limitada e filtrada da composição de duelo |
| `YuGiOh-Unrestricted.Hubs/Runtime/{DuelBoard,DuelState,DuelCommandRules,MatchRuntime}.cs` | Identidade, ciclo de vida, movimentação, estrutura de comandos, planos e revisões |
| `YuGiOh-Unrestricted.Hubs/{GameHub,GameConnections}.cs` | Feedback de comando ausente e tratamento de falha de entrega sem desfazer a ação |
| `YuGiOh-Unrestricted.Hubs/YuGiOh-Unrestricted.Hubs.csproj` | Acesso aos tipos internos pela suíte de invariantes |
| `YuGiOh-Unrestricted/Pages/{Battle,DeckBuilder,Decks}.razor` | Parâmetros coerentes com a zona, botões aplicáveis e contagens em `long` |
| `YuGiOh-Unrestricted.Tests/Unit/{DuelStateTests,DuelInvariants}.cs` e `Integration/DuelIntegrityTests.cs` | Testes do agregado, invariantes reproduzíveis, integração SQLite/SignalR e falha de entrega simulada |

## 19. Testes anteriores e novos

Os 81 testes anteriores foram preservados sem adaptações. Os novos casos cobrem inicialização e cópias da mesma carta, dados inválidos preservando a preparação, transferência entre controles, múltiplos destinos, índices, referências vencidas, compra, embaralhamento, visibilidade, vida, sorteios e fim. A integração usa SQLite migrado e SignalR para verificar edição e exclusão após a seleção, vínculo órfão sintético, contrato de compra com quantidade omitida e ausência de IDs internos no payload. Uma falha de envio é injetada após a aplicação de uma compra e o teste exige que a sequência, a carta e o evento sejam preservados.

## 20. Resultados dos testes de invariantes

As sementes `5129`, `27017` e `20261218` executam 360 comandos cada, somando 1.080 verificações por execução da suíte. A geração escolhe ações válidas e inválidas com pseudoaleatoriedade reproduzível. O embaralhamento de teste usa aleatoriedade controlada e asserções sobre permutação e conservação. As verificações incluem identidade, origem, ocupação exclusiva, projeções privadas, consentimento, histórico monotônico e ausência de sucesso para rejeição. A primeira rodada da semente `27017` não produziu uma aprovação válida por acaso. O gerador passou a responder a uma solicitação pendente para garantir que cada semente exercitasse esse caminho.

## 21. Resultados de compilação

| Comando / verificação | Resultado |
| --- | --- |
| `dotnet restore YuGiOh-Unrestricted.sln -p:NuGetAuditMode=all` | Saída zero |
| `dotnet build YuGiOh-Unrestricted.sln -c Debug --no-restore` | Zero avisos e zero erros |
| `dotnet build YuGiOh-Unrestricted.sln -c Release --no-restore` | Zero avisos e zero erros |
| `dotnet test --solution YuGiOh-Unrestricted.sln -c Debug --no-build --no-restore` | 97 aprovados, zero falhas e zero ignorados |
| `dotnet test --solution YuGiOh-Unrestricted.sln -c Release --no-build --no-restore` | 97 aprovados, zero falhas e zero ignorados |

`dotnet ef migrations has-pending-model-changes` não encontrou diferenças entre modelo e snapshot. As seis migrations foram aplicadas na base de navegador, com o aviso operacional histórico de `AddMatchPlayers` preservado. O SQLite de validação produziu `PRAGMA integrity_check = ok` e nenhuma linha em `PRAGMA foreign_key_check`.

## 22. Auditoria de dependências

`dotnet list YuGiOh-Unrestricted.sln package --vulnerable --include-transitive --format json --no-restore` consultou os cinco projetos. O NuGet não reportou vulnerabilidades diretas ou transitivas. Nenhuma versão ou referência de pacote foi alterada.

## 23. Validação no navegador

Foram executados 13 cenários no Microsoft Edge em loopback com banco recém-migrado. Dois contextos independentes representaram os jogadores, um terceiro testou acesso sem assento e outro abriu o login em viewport móvel. As contas e as imagens de teste eram sintéticas. A rodada final usou a mesma compilação Debug da suíte. Duas passagens anteriores do cenário novo exigiram ajustar a automação para aguardar a renderização do checkbox e do seletor de posição no deck.

| Cenário | Resultado observado |
| --- | --- |
| Cadastro, login, catálogo e decks | Cadastros e logins concluídos. O operador importou o lote sintético, a conta comum teve acesso recusado e a reimportação ignorou duplicatas. Criação, renomeação, adição e remoção de cópias persistiram |
| Sala, seleção e preparação | O host criou a sala, o convidado entrou, ambos selecionaram os próprios decks e marcaram `Ready`. O terceiro recebeu mensagem de acesso indisponível e HTTP 409 ao tentar a sala cheia |
| Compra e embaralhamento | Foram executados na mesa própria. Após esvaziar a pilha, a próxima compra mostrou `That deck is empty.` e manteve a mão. O embaralhamento da pilha vazia apareceu nos dois logs |
| Movimento entre zonas e lados | Mão, campo, cemitério e retorno ao deck foram usados. A carta movida para a mão adversária permaneceu no campo até a aprovação. Depois da aprovação, o campo de origem ficou livre e a mão destinatária aumentou |
| Posição e visibilidade | Revelação da mão mostrou a carta ao outro contexto. Colocação face para baixo em defesa ocultou a identidade. Mudar posição, virar para cima e ocultar de novo atualizaram a perspectiva adversária |
| Vida, dado e moeda | Os valores e resultados gerados no servidor foram observados no contexto oposto. A alteração própria de 8000 para 7900 apareceu no histórico |
| Permissões dinâmicas | Pedido aprovado, recusado e cancelado. Consentimento geral ligado permitiu abertura imediata, e desligado voltou a exigir aprovação |
| Visualizações temporárias | Mão inteira e seleção múltipla do deck foram abertas para o solicitante. Ambos conseguiram encerrar uma visualização |
| Log, reentrada e fim | Histórico igual nos dois contextos, sem nome da carta privada. Reentrada recuperou o log e o fim manual foi exibido pelos dois jogadores |
| Logout e viewport móvel | A sessão encerrada perdeu o acesso à mesa. Tela de login renderizou no contexto móvel |

O console da rodada final registrou o 409 esperado no lobby e a falta do favicon, ambos já conhecidos. Não houve exceção de JavaScript. Slots incompatíveis, índices inválidos e referências externas foram exercitados de forma direta na suíte, enquanto a rejeição de compra vazia foi observada na interface.

## 24. Matriz de resolução da auditoria original

| Item | Estado | Evidência |
| --- | --- | --- |
| I03 · Deck sem verificação de propriedade | RESOLVIDO | Controle da Tarefa 03 preservado na consulta específica do duelo e na verificação da seleção |
| I04 · Comandos sem autoridade do participante | RESOLVIDO | Assentos persistidos, sessão e vínculo mantidos. Ações sobre a origem ou o destino adversário exigem consentimento |
| I05 · Estado completo no canal de duelo | RESOLVIDO | Projeções por destinatário, referências rotativas e verificação direta dos payloads. IDs estáveis não são enviados |
| I08 · Sobrescrita e mutações em etapas | RESOLVIDO | Proteção de slots da Tarefa 03 mantida. Origem, destino, capacidade, inserção, flags e revisão passam pelo mesmo caminho. Testes verificam conservação |
| I09 · Snapshot fora do lock e sem versão | RESOLVIDO | A publicação permanece sob o gate, com revisão para roster e comando finalizado. Falha simulada de entrega não refaz a mutação |
| I10 · Ciclo da conexão | RESOLVIDO | O descarte de `HubConnection` existente em `Battle.DisposeAsync` foi preservado. O tratamento operacional é retomado na Tarefa 06 |
| I11 · Partidas em memória sem descarte ou coordenação | PARCIALMENTE RESOLVIDO | Fim funcional preserva histórico e encerra mutações. Expiração, recuperação, descarte e múltiplas instâncias seguem fora do escopo |
| I16 · Integridade dos assentos | RESOLVIDO | Constraints e reserva atômica da Tarefa 04 continuam vigentes. A identidade das cartas registra o assento persistido de origem |
| I18 · Parâmetros de formulário desconectados | RESOLVIDO | Caminhos HTTP retirados na Tarefa 03. UI anuncia apenas ações com representação na zona e usa os mesmos comandos validados pelo servidor |
| I24 · Ausência de suíte automatizada | PARCIALMENTE RESOLVIDO | 97 testes aprovados e sequências reproduzíveis de conservação. Carga e ambiente distribuído não foram testados nesta etapa |
| I27 · Finalização e regras ausentes | PARCIALMENTE RESOLVIDO | Fim manual e preservação do histórico verificados. Regras automáticas e determinação de vencedor ficam fora do produto desta etapa |
| I32 · Prontidão e sorteios reentrantes | RESOLVIDO | Preparação única, resultados gerados no servidor e reenvios sem efeito, com histórico comum |

## 25. Problemas pendentes e limitações

- As partidas e o histórico duram enquanto o processo estiver ativo. Falhas de rede prolongadas, retomada automática, expiração e descarte pertencem à Tarefa 06. O ensaio de entrega cobre uma falha localizada depois do commit da ação.
- Decks persistidos fora dos limites já existentes do produto continuam disponíveis para edição. A seleção no duelo rejeita a composição inteira até que ela seja corrigida. O carregamento já aprovado é uma cópia congelada.
- A compra continua unitária. O comando de movimento desloca uma única instância. A visualização pode abranger várias instâncias conforme a autorização. Nenhuma zona nova, regra de turno, avaliação de cartas permitidas ou condição automática de vitória foi incluída.
- A sincronização posterior pode interromper acesso privado que o servidor já revogou. Conteúdo anteriormente visto ou já em trânsito permanece sujeito aos limites existentes da entrega.

## 26. Critérios de aceitação individualizados

| Critério | Estado | Evidência |
| --- | --- | --- |
| Estabelecer o baseline e reavaliar os itens da auditoria | ATENDIDO | 81 testes prévios e matriz da seção 24 |
| Mapear estado e estabelecer invariantes verificáveis | ATENDIDO | Inventário e `DuelInvariants`, com checagens após comandos de três sementes |
| Expandir as cópias em instâncias distintas e sem vazamento de ID | ATENDIDO | Teste de inicialização e inspeção dos payloads e projeções próprias/adversárias |
| Validar proprietário, vínculo ao assento e composição | ATENDIDO | Suíte de autorização e consulta específica ao SQLite com relação de catálogo auditada |
| Tratar deck ausente, vazio, inconsistente, excessivo ou com risco de overflow | ATENDIDO | Limites verificados antes de alocar, vínculo órfão sintético, contagens `int.MaxValue` e rejeição sem perda da preparação |
| Definir política para editar ou excluir durante preparação | ATENDIDO | Integração alterou e excluiu deck já selecionado, preservando a cópia congelada |
| Iniciar uma só vez e preservar o histórico no encerramento | ATENDIDO | Reenvio de `Ready`, sincronização repetida, `EndDuel` e novas mutações recusadas |
| Conservar quantidade, identidade, origem e exclusividade após movimentos | ATENDIDO | Sequências reproduzíveis, transferências autorizadas, posição no deck e validação de slots |
| Rejeitar origem ou destino inválido sem mutação do tabuleiro | ATENDIDO | Slot ocupado, índices fora da faixa, enums inválidos, referências vencidas e referências de outra partida |
| Preparar alterações compostas antes de aplicar | ATENDIDO | Carregamento validado antes da troca, duas ordens antes do início e movimento validado e preparado antes de retirar |
| Comprar uma carta, rejeitar quantidade inválida e lidar com pilha vazia | ATENDIDO | Teste unitário de extremos, contrato SignalR com quantidade omitida e feedback da pilha vazia |
| Embaralhar deck vazio, unitário e maior preservando privacidade | ATENDIDO | Testes de conservação e troca de referência sem depender de ordem diferente |
| Controlar posição e visibilidade pelos estados representados | ATENDIDO | Testes de zonas, flags e privacidade, com validade da referência por perspectiva |
| Proteger vida, aritmética e sorteios contra replay | ATENDIDO | Limites `Int32`, autorização própria, valores sincronizados e log único |
| Evitar solicitações obsoletas, duplicadas e visualizações órfãs | ATENDIDO | Versões da origem e destino, fechamento do conjunto ao mover, aprovação individual e consentimento geral revalidado |
| Gerar log público coerente e manter commit se falhar a entrega | ATENDIDO | Ação executada e reentrada após erro de envio simulado, eventos privados ausentes e ausência de sucesso em rejeição |
| Validar funcionamento em banco temporário e no navegador | ATENDIDO | Resultados da seção 23 |
| Executar restore, builds, testes, auditoria e check das migrations | ATENDIDO | Resultados das seções 21 e 22 |
| Preservar banco original, branch, índice e migrations | ATENDIDO | Hashes, estado do Git e `git diff --check` da seção 27 |
| Validar recuperação após reinício e coordenação distribuída | NÃO VERIFICADO | Cenários operacionais fora da Tarefa 05 |

## 27. Estado final do Git

Branch `Codex`, HEAD `14e9b9b`, sem divergência de `origin/Codex`, com o índice igual ao registro inicial. As alterações estão no working tree. Nenhum commit, push ou troca de branch foi realizado. Migrations históricas, snapshot EF e dependências foram preservados. `git diff --check` passou. Os hashes de `game.db`, `game.db-wal` e `game.db-shm` foram comparados antes e depois, com igualdade nos três arquivos. Os testes e o navegador usaram bases sintéticas isoladas.

## 28. Conclusão

- **Integridade e conservação.** A revisão acompanhou cada criação e movimentação de instância, incluindo reposicionamento na mesma zona. Ela ajustou a preservação de flags nas listas e validou os três cenários reproduzíveis de conservação, com 1.080 passos em cada configuração.
- **Atomicidade, comandos, permissões e privacidade.** A revisão confrontou o plano com suas origens e destinos, adicionou obsolescência imediata para solicitações invalidadas e verificou falha de envio posterior ao commit. Os testes compararam os eventos das duas perspectivas e inspecionaram payloads reais.
- **Regressões, arquitetura e escopo.** A suíte e os builds foram repetidos em Debug e Release após as correções. Os fluxos da mesa foram conferidos no Edge com a aplicação migrada. O protocolo continua com um caminho de mutação, e a infraestrutura de banco e o armazenamento em memória foram mantidos.

A suíte passou de 81 para 97 casos. A integridade das cartas, a aplicação atômica das operações e as regras de autorização estão verificadas no escopo funcional desta tarefa.
