# Tarefa 10 · Modernização visual e experiência do usuário

## 1. Resumo executivo

A interface do Unrestricted recebeu identidade de fantasia moderna, editor de decks com catálogo em paralelo, mesa de duelo adaptativa e seleção de idioma. A correção da paginação sincroniza endereço e resultados durante a navegação interna. O detalhe do catálogo usa um diálogo modal com foco controlado.

As evidências usam dois jogadores em contextos independentes do Edge e bancos SQLite temporários. As comparações usam o diagnóstico da Tarefa 09 e as referências funcionais e de arquitetura da Tarefa 08. [Tarefa 08](tarefa-08-qualidade-arquitetura.md) · [Tarefa 09](tarefa-09-avaliacao-frontend.md).

## 2. Identidade visual implementada

Grafite e azul profundo formam os planos de fundo. Dourado discreto identifica ações primárias, foco e seleção. As cores das zonas são combinadas com rótulos ou marcações. Títulos usam Georgia e o restante usa a família de interface do sistema. A imagem original da página inicial é local, pesa cerca de 214 kB e é carregada apenas nessa página. Os ativos existentes, a aparência das cartas importadas e o verso usado pela aplicação foram preservados.

## 3. Sistema visual e componentes reutilizáveis

As variáveis de `site.css` centralizam cores, bordas, sombras e foco. Classes comuns padronizam botões, campos, painéis, estados vazios e alertas. `duel.css` concentra a geometria do campo e dos painéis. `CardAttributes` exibe os atributos existentes no editor e no duelo. `DuelParticipant`, `DuelPermissions` e `DuelLog` apresentam dados da projeção recebida pelo assento. O foco visível, o suporte à preferência por movimento reduzido e os estados desativados são compartilhados.

## 4. Alterações por tela

| Tela | Alteração |
| --- | --- |
| Início | Apresenta o produto e os acessos principais conforme a sessão. |
| Login e cadastro | Formulário centralizado, rótulos visíveis, ações diferenciadas e orientação de mínimo de três caracteres. Os endpoints, a unicidade, o hashing, os limites existentes e as sessões seguem o contrato atual. |
| Lobby | Criar sala, entrar por código e abrir decks têm ações distintas. A página apresenta erros dos próprios formulários, preservando a resposta de conflito para as chamadas anteriores. |
| Decks | Lista, contagens, estado vazio e criação seguem o mesmo sistema de apresentação. |
| Editor e catálogo | Composição e resultados compartilham a tela larga. O celular usa cartões menores, grade adaptável e lista de composição com rolagem própria. A paginação fica acima e abaixo dos resultados. |
| Detalhe de carta | Imagem com proporção preservada, informações originais e fechamento por botão ou Escape. |
| Importação | O formato `NewCards.json`, o limite existente e o retorno de processamento aparecem na interface do operador. |
| Estados gerais | Rotas indisponíveis e estados de preparação, conexão, fim e expiração usam o mesmo sistema visual. |

## 5. Organização do tabuleiro desktop

A região esquerda apresenta carta ou zona e as ações contextuais. A central mantém o campo adversário acima do próprio, com mão, totais de vida, cemitérios, decks, compra, embaralhamento, dado e moeda. À direita, pedidos que aguardam o jogador aparecem antes das decisões, com ações de consentimento e visão temporária próximas do log público. Código, fase e conexão ficam no cabeçalho compacto.

A geometria usa sete colunas por linha de campo, com altura de slot definida pelo viewport e pela orientação. Cartas em defesa giram dentro do próprio slot. Na seleção, o realce e o alvo interativo passam a ocupar o mesmo espaço que a posição vazia.

## 6. Organização do tabuleiro mobile

Em telas estreitas a mesa ocupa uma coluna. Os atalhos de detalhes e de log e permissões abrem painéis inferiores com rolagem própria. O contador indica pedidos recebidos pendentes. A mão e o conjunto de versos do adversário podem rolar internamente. Em paisagem a mesa reduz a altura dos slots e torna a navegação e os controles mais compactos. As duas orientações mantêm as mesmas ações e projeções.

## 7. Internacionalização

O idioma inicial é inglês. O seletor alterna `en` e `pt-BR` no mesmo circuito Blazor. Um cookie de preferência, com prazo de um ano e escopo do site, alimenta a renderização após navegação e recarregamento. A preferência não contém dados de conta. O atributo `lang` acompanha a escolha. Os recursos localizam a interface, a validação, estados de sessão e conexão, resultados fixos e mensagens públicas de texto fixo. Nomes, descrições e atributos das cartas vêm do catálogo original.

## 8. Correções dos problemas da Tarefa 09

- O editor usa parâmetros de query do Blazor para pesquisa, tipo, página e detalhe. Navegar pelo histórico provoca nova resolução dos resultados com os mesmos controles de sessão e proprietário. O tamanho da página continua em 50.
- A malha do campo controla a largura dos slots durante ocupação, defesa e escolha de posição. A mesa não precisa aumentar a largura do documento para mostrar os slots.
- O diálogo `showModal()` limita a interação com o fundo, recebe foco no fechamento e devolve o foco ao item de origem. A imagem mantém a proporção em tela estreita, com o fechamento ao alcance na área útil.
- A interface contém os erros do lobby, e as ações, o feedback, as permissões e o log têm regiões próprias. Os tons de texto e navegação substituem o azul de link padrão que tinha baixo contraste.

## 9. Comparações visuais antes e depois

As 44 capturas modernas usam nomes e cartas sintéticos. Os arquivos estão agrupados por navegação, editor, tabuleiro e estados do duelo.

| Situação | Antes | Depois |
| --- | --- | --- |
| Início em desktop | [Navegação textual](tarefa-09-capturas/01-navegacao/home-1366x768.png) | [Início em inglês](tarefa-10-capturas/01-navegacao/home-signed-out-en.png) · [Início autenticado em português](tarefa-10-capturas/01-navegacao/home-pt.png) |
| Catálogo em desktop | [Cards grandes e busca abaixo da composição](tarefa-09-capturas/02-decks-catalogo/catalog-1366x768.png) | [Editor e catálogo em inglês](tarefa-10-capturas/02-decks/editor-en.png) · [Em português](tarefa-10-capturas/02-decks/editor-pt.png) |
| Detalhe em 390 × 844 | [Diálogo extravasando](tarefa-09-capturas/02-decks-catalogo/catalog-dialog-390x844.png) | [Diálogo no viewport](tarefa-10-capturas/02-decks/detail-en-390x844.png) · [Detalhe em português](tarefa-10-capturas/02-decks/detail-pt.png) |
| Mesa povoada em desktop | [Campo vertical entre painéis](tarefa-09-capturas/03-tabuleiro/duel-dense-1366x768.png) | [Três regiões](tarefa-10-capturas/03-tabuleiro/board-1366x768.png) |
| Mesa povoada em 390 × 844 | [Linha rival cortada](tarefa-09-capturas/03-tabuleiro/duel-dense-390x844.png) | [Campo inteiro na largura](tarefa-10-capturas/03-tabuleiro/board-390x844.png) |
| Escolha de slot em 390 × 844 | [Slots fora da origem](tarefa-09-capturas/03-tabuleiro/duel-placing-390x844.png) | [Realce dentro dos slots](tarefa-10-capturas/03-tabuleiro/choose-slot-portrait.png) |

| Pasta | Outras evidências |
| --- | --- |
| `01-navegacao` | Login [desktop inglês](tarefa-10-capturas/01-navegacao/login-en.png), [retrato](tarefa-10-capturas/01-navegacao/login-mobile.png) e [português](tarefa-10-capturas/01-navegacao/login-pt.png). [Cadastro concluído](tarefa-10-capturas/01-navegacao/registration-en.png). Lobby [inglês](tarefa-10-capturas/01-navegacao/lobby-en.png) e [português](tarefa-10-capturas/01-navegacao/lobby-pt.png). |
| `02-decks` | Decks [inglês](tarefa-10-capturas/02-decks/decks-en.png) e [português](tarefa-10-capturas/02-decks/decks-pt.png). Importação [inglês](tarefa-10-capturas/02-decks/import-en.png) e [português](tarefa-10-capturas/02-decks/import-pt.png), com [erro de arquivo](tarefa-10-capturas/02-decks/import-invalid-pt.png). Detalhe [desktop](tarefa-10-capturas/02-decks/detail-en-1366x768.png) e [celular em paisagem](tarefa-10-capturas/02-decks/detail-en-844x390.png). |
| `03-tabuleiro` | Mesa vazia em [retrato](tarefa-10-capturas/03-tabuleiro/board-empty-portrait.png) e [paisagem](tarefa-10-capturas/03-tabuleiro/board-empty-landscape.png). Detalhe no duelo [desktop](tarefa-10-capturas/03-tabuleiro/board-card-details-en.png) e [celular em português](tarefa-10-capturas/03-tabuleiro/board-card-details-pt.png). As cartas em defesa e ocultas aparecem na matriz da seção 10. |
| `04-estados` | Preparação [inglês](tarefa-10-capturas/04-estados/prepare-en.png) e [português](tarefa-10-capturas/04-estados/prepare-pt.png). Pedidos [inglês](tarefa-10-capturas/04-estados/permission-en.png) e [português](tarefa-10-capturas/04-estados/permission-pt-landscape.png). Visão temporária do [solicitante](tarefa-10-capturas/04-estados/temporary-view-en-portrait.png) e do [jogador afetado](tarefa-10-capturas/04-estados/temporary-view-pt-landscape.png). [Log público](tarefa-10-capturas/04-estados/log-en-portrait.png), reconexão [do navegador](tarefa-10-capturas/04-estados/browser-reconnecting-en.png) e [do adversário](tarefa-10-capturas/04-estados/opponent-reconnecting-en.png). [Confirmação de encerramento](tarefa-10-capturas/04-estados/confirm-end-portrait.png) e duelo encerrado em [inglês](tarefa-10-capturas/04-estados/finished-en-portrait.png) e [português](tarefa-10-capturas/04-estados/finished-pt-landscape.png). |

## 10. Responsividade e acessibilidade

O Edge avaliou a mesa ocupada em oito resoluções em pixels CSS. A tabela mostra a largura do layout e a do documento, já descontada a barra vertical quando desenhada pelo navegador. Nenhuma zona extrapolou esses limites e as cartas em defesa ficaram dentro de seus slots.

| Viewport | Layout | Documento | Captura |
| --- | ---: | ---: | --- |
| 1366 × 768 | 1351 | 1351 | [Desktop](tarefa-10-capturas/03-tabuleiro/board-1366x768.png) |
| 1920 × 1080 | 1920 | 1920 | [Desktop](tarefa-10-capturas/03-tabuleiro/board-1920x1080.png) |
| 2560 × 1440 | 2560 | 2560 | [Desktop](tarefa-10-capturas/03-tabuleiro/board-2560x1440.png) |
| 768 × 1024 | 768 | 768 | [Tablet](tarefa-10-capturas/03-tabuleiro/board-768x1024.png) |
| 1024 × 768 | 1009 | 1009 | [Tablet](tarefa-10-capturas/03-tabuleiro/board-1024x768.png) |
| 360 × 800 | 360 | 360 | [Celular em retrato](tarefa-10-capturas/03-tabuleiro/board-360x800.png) |
| 390 × 844 | 390 | 390 | [Celular em retrato](tarefa-10-capturas/03-tabuleiro/board-390x844.png) |
| 844 × 390 | 844 | 844 | [Celular em paisagem](tarefa-10-capturas/03-tabuleiro/board-844x390.png) |

Em 390 px, o teste verificou a geometria antes e depois de habilitar a escolha de slot. Em paisagem há rolagem vertical para alcançar os controles mais baixos. O teste de ampliação conferiu o reflow equivalente a 200% com viewport CSS de 683 × 384 e a escala visual de 2× por pinça emulada. A checagem de teclado percorreu os campos de login, o foco inicial e o ciclo de Tab no diálogo, Escape, fechamento pelo fundo e retorno ao item. O duelo mobile usou eventos de toque do protocolo do Edge.

Nos pares verificados, o texto da navegação mede 10,10:1, o estado ativo mede 11,09:1 e a identificação do rival mede pelo menos 9,16:1 no tom de fundo amostrado. A verificação foi pontual. [Critério de contraste](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html) · [Padrão de diálogo modal](https://www.w3.org/WAI/ARIA/apg/patterns/dialog-modal/).

## 11. Avaliação de desempenho

A comparação usa sessões locais em Release no Edge 159.0.4402.55, com Kestrel em loopback e SQLite temporário. O catálogo teve mil itens sintéticos, 50 resultados por página. O ensaio do duelo executou 120 ações sequenciais com dois jogadores e terminou com 160 eventos públicos.

| Medida | Tarefa 09 | Tarefa 10 |
| --- | ---: | ---: |
| Busca até 50 resultados estáveis | 70,13 ms | 84,29 ms |
| Altura do editor com resultados em 1366 × 768 | 5.279 px | 3.200 px |
| Altura do editor com resultados em 390 × 844 | 23.068 px | 5.586 px |
| Tempo das 120 ações do duelo | 1,89 s | 1,82 s |
| Mediana e p95 de ação até atualização | 15,08 / 25,24 ms | 15,33 / 21,45 ms |
| Eventos renderizados no log | 50 | 50 |
| Payload observado nos circuitos | 553.883 B | 637.258 B |
| Reconexão após interromper WebSocket | 4,01 s | 4,25 s |

O catálogo usa carregamento preguiçoso nas 50 miniaturas de resultado e mantém o detalhe sob demanda. Em 390 × 844, a altura da página com resultados caiu cerca de 76%. O log continuou limitado a 50 eventos. Na rodada de 120 ações, os elementos ativos do documento passaram de 358 a 400 por aba. O payload observado do Blazor aumentou cerca de 15%, e a recarga simultânea das abas variou de 134 para 283 ms. A busca marcou 66,56 ms em outra rodada local. Esses valores são amostras com dados sintéticos e temporizadores de bancada, sem estimativa de desempenho em rede móvel real. O ensaio representativo mede a interface em dois circuitos.

## 12. Testes automatizados

- Restore realizado para a solução e para o projeto de benchmark. Builds Debug e Release concluídos com zero avisos e zero erros.
- Suíte completa com 134 aprovados, zero falhas e zero ignorados em cada configuração. Os testes existentes de invariantes permanecem incluídos e cobrem 1.080 passos por execução.
- Auditoria NuGet direta e transitiva sem vulnerabilidades reportadas para os cinco projetos da solução e o benchmark.
- `PRAGMA integrity_check` e `foreign_key_check` em bancos temporários. Sete migrations aplicadas, sem migrations pendentes nos bancos validados e sem alteração de modelo detectada pelo EF Core.
- Conferência de espaços e `git diff --check` concluídos.

## 13. Validação funcional

Os 19 cenários anteriores passaram. A rodada de evidências incluiu duas verificações adicionais de editor e localização. O ensaio separado de toque passou com dois jogadores em orientações diferentes. Foram 22 cenários aprovados nas rodadas de aceitação do Edge. Uma verificação complementar confirmou a mensagem localizada para arquivo de importação com nome inválido.

- O catálogo avançou, recuou, acompanhou o histórico e recarregou sem deixar resultados obsoletos. O teste mudou filtros e pesquisa, abriu os detalhes, conferiu Escape e clique no fundo e confirmou o foco no controle de origem.
- Cadastro, login, logout, criação e edição de decks, importação autorizada, negativa para terceiro, preparação e início de partida passaram no fluxo de navegador.
- Na partida móvel, a compra, a colocação em defesa e virada para baixo, a ida ao cemitério, moeda, dado, autorização individual, visão temporária, log e encerramento foram exercitados por toque. A preferência de idioma foi alterada com pedido pendente e a sequência pública permaneceu a mesma. A visão privada apareceu somente para o destinatário previsto.
- A rodada dos dois circuitos verificou consentimento geral e revogação, recusa e cancelamento, interrupção real do WebSocket de teste, restauração do estado e do log, substituição de aba, encerramento e expiração. As capturas contêm apenas dados sintéticos e foram feitas com os campos de senha vazios.

O roteiro está em `benchmarks/browser/run-browser.mjs`. A opção `YGO_BROWSER_EVIDENCE=1` habilita as verificações de histórico do catálogo, teclado e idioma. `YGO_BROWSER_MOBILE_ONLY=1` executa a partida por toque em um banco separado.

## 14. Limitações conhecidas

Resumo de pedidos e visões e mensagens públicas com parâmetros chegam do hub como frases em inglês já formatadas. A interface localiza o que é estático e marca as frases de origem em inglês para tecnologias assistivas. O conteúdo, a ordem e a visibilidade dos eventos do protocolo permanecem íntegros. A execução em celular e tablet usou emulação no Edge. Safari, aparelhos físicos, teclado virtual e redes móveis reais não fizeram parte da bancada.

## 15. Decisões que dependem da aprovação do responsável pelo produto

A tradução das frases dinâmicas do hub precisa de autorização para acrescentar identificadores de mensagem e parâmetros públicos localizáveis ao contrato. A alteração deverá preservar o texto compatível, as projeções de privacidade e a sequência dos eventos.

## 16. Estado final do Git

A branch `Codex` partiu limpa em `c60807b`, alinhada à referência local `origin/Codex`. O HEAD e o índice foram preservados. As mudanças ficam nas telas, nos estilos, nos recursos de idioma, no retorno visual do lobby, no roteiro do navegador e nos entregáveis.

O banco definitivo permaneceu fora dos hosts de execução. A comparação SHA-256 confirmou a identidade do arquivo SQLite antes e depois. As sete migrations históricas e os contratos do hub, da autenticação e da persistência foram preservados. Nenhum commit ou push foi realizado.

## 17. Conclusão

A interface preserva o duelo manual e expõe o campo, os detalhes e as autorizações com menos deslocamento entre ações. A paginação, o foco e o acesso aos slots passaram nas verificações do navegador. A tradução das frases parametrizadas do protocolo permanece como decisão de escopo.
