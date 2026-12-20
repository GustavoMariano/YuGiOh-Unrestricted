# Tarefa 11.1 · Correções funcionais e de usabilidade

## 1. Problemas relatados

A busca por nome distinguia maiúsculas de minúsculas. O editor não abria resultados para nome vazio com o filtro Todos e limpava a pesquisa após editar a composição. Os pontos de vida só podiam ser alterados pelo próprio jogador, com valor assinado em um único controle. O log deixava de acompanhar eventos novos após rolar para cima.

## 2. Causas identificadas

- A comparação de nomes traduzida para SQLite não dobrava caixa. O editor consultava o catálogo apenas se nome ou tipo tivesse conteúdo.
- Os formulários de inclusão e remoção enviavam o identificador da carta. O redirecionamento seguinte reconstruía o endereço do editor sem a pesquisa.
- O tabuleiro renderizava o controle de vida somente no campo próprio e o servidor rejeitava a seleção do outro assento.
- A rolagem guardava um estado que só acompanhava o log se ele já estivesse próximo do fim.

## 3. Correções realizadas

- Busca por trecho literal em qualquer posição, com comparação ordinal sem distinção de caixa. A parametrização usa a expressão SQL somente para o texto da busca. O filtro de tipo, a ordenação e as páginas de 50 resultados foram preservados.
- A submissão de nome vazio consulta o catálogo para Todos, Monstro, Magia ou Armadilha. O marcador de pesquisa permite distinguir essa submissão da abertura inicial do editor.
- Adicionar e remover cartas ou cópias preserva termo, tipo e página no redirecionamento. O navegador restaura a rolagem da janela e dos painéis quando o armazenamento da aba e o espaço disponível permitem.
- Cada participante tem um campo de quantidade e botões `+` e `−` junto ao respectivo total. Os nomes dos controles acessíveis identificam o participante.
- Ao chegar um evento novo, o log apresenta a janela mais recente e rola até o fim. A consulta de páginas anteriores segue disponível e dura até chegar outro evento ou o jogador voltar à janela recente. Reabrir o painel móvel na janela recente também leva ao fim.

## 4. Nova regra de controle dos pontos de vida

Cada um dos dois participantes pode aumentar e diminuir a vida de qualquer um dos assentos da partida ativa. O comando não solicita autorização. A sessão, o vínculo à partida, a integridade do comando e a faixa numérica já representável continuam sendo verificados. O consentimento geral e os pedidos individuais continuam regendo as operações sobre cartas.

O log registra o autor da ação, o participante afetado e os totais anterior e posterior. A localização usa os metadados do protocolo da Tarefa 10.1, com os recursos em português e inglês. Um total negativo continua válido. A alteração de vida não encerra o duelo. [Tarefa 10.1](tarefa-10-01-internacionalizacao.md).

## 5. Arquivos modificados

| Área | Arquivos |
| --- | --- |
| Consulta e edição | `CardService.cs`, `DeckBuilder.razor`, `DeckEndpoints.cs`, `DeckEditorUrl.cs` e `interface.js` |
| Vida e localização | `DuelState.cs`, `DuelMessageText.cs`, `Battle.razor`, `DuelParticipant.razor`, `DuelText.cs`, `UiText.resx` e `UiText.pt-BR.resx` |
| Acompanhamento do log | `DuelLog.razor` e `duel-log.js` |
| Testes | `CardServiceTests.cs`, `DuelLifeControlTests.cs`, `DuelStateTests.cs`, `DuelPermissionsTests.cs`, `DuelPrivacyTests.cs`, `browser-check.mjs`, `localized-duel.mjs` e `usability-check.mjs` |

## 6. Testes adicionados ou atualizados

Os dois casos novos de integração cobrem busca paginada e alteração de vida. A busca inclui os quatro termos pedidos, tipos, nome vazio e um trecho com acento e caracteres literais. A vida cobre as oito combinações de autor, alvo e sinal, a ausência de pedidos sobre cartas, a sincronização, o log bilíngue e o bloqueio de um terceiro sem vínculo, inclusive quando conectado a outra sala.

Os três testes anteriores com a regra substituída tiveram apenas as expectativas pertinentes ajustadas. A suíte continua verificando repetição de sequência, limites da representação numérica, privacidade, ordem do log e revogação de consentimento de cartas. As verificações de invariantes foram preservadas.

Restore concluído. Os builds em Debug e Release passaram com zero erros e zero avisos. A suíte completa passou com 144 testes em cada configuração, sem falhas ou ignorados. Os 1.080 passos de invariantes por execução foram mantidos.

## 7. Validação funcional

A regressão funcional passou em 23 cenários no Edge 159.0.4402.72.

- `skull`, `Skull`, `SKULL` e `sk` produziram a mesma primeira página no filtro Monstro. Nome vazio abriu resultados nos quatro filtros e manteve a paginação.
- Adição na segunda página, inclusão de cópia, remoção de cópia e remoção da carta preservaram termo, tipo, página e resultados. A primeira inclusão também restaurou a posição da janela.
- As duas perspectivas exibiram os totais atualizados e as mensagens públicas de vida com autor, alvo e valores. Os testes de integração cobriram os dois sinais para cada combinação e bloquearam a atuação de terceiros.
- Eventos sucessivos levaram o log ao fim a partir do início, de uma posição intermediária e do fim. A paginação de histórico, a retomada após interrupção do WebSocket e a reabertura do painel móvel foram verificadas com a janela de 50 eventos preservada.

O roteiro do navegador foi executado em modo funcional. A rodada usou apenas os eventos necessários para conferir a paginação e a continuidade do log.

## 8. Evidências visuais

| Fluxo | Capturas |
| --- | --- |
| Catálogo na página 2 após adicionar uma carta | [Pesquisa e composição](tarefa-11-01-capturas/catalogo-pagina-2.png) |
| Mudanças de vida dos dois participantes | [Inglês](tarefa-11-01-capturas/vida-en.png) · [Português](tarefa-11-01-capturas/vida-pt.png) |
| Acompanhamento da janela recente | [Eventos sucessivos](tarefa-11-01-capturas/log-atualizado.png) · [Painel móvel reaberto](tarefa-11-01-capturas/log-mobile-reaberto.png) |
| Histórico após reconexão | [Inglês](tarefa-11-01-capturas/history-en.png) · [Português](tarefa-11-01-capturas/history-pt.png) |

As capturas foram feitas com contas, cartas e partidas sintéticas em SQLite temporário. A captura móvel foi emulada pelo Edge.

## 9. Limitações conhecidas

A restauração de rolagem depende de `sessionStorage` na mesma aba e do espaço disponível após a edição. Uma composição que encolhe pode ter a posição final ajustada pelo navegador. A verificação móvel foi feita por emulação.

## 10. Estado final do Git e do banco definitivo

A branch `Codex` permaneceu em `c60807b`, com HEAD e índice idênticos ao início e com as alterações das tarefas anteriores preservadas. `git diff --check` passou. Nenhum commit ou push foi realizado.

O SHA-256 do banco definitivo ficou idêntico. Os bancos temporários passaram em `integrity_check` e `foreign_key_check`, com as sete migrations históricas aplicadas. O EF Core não detectou alterações de modelo pendentes.

## 11. Conclusão

As buscas retornam resultados consistentes entre caixa, filtro, página e edições. Os controles de vida permitem que os dois jogadores ajustem os dois totais e acompanhem o resultado no log, que volta à janela recente ao receber novos eventos.
