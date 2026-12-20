# Tarefa 11.2 · Interações e fluidez dos duelos

## 1. Interações implementadas

A mesa oferece arraste no desktop, seleção seguida de clique ou toque no destino, menu contextual, prévia por hover, visualização ampliada e ações em grupo. Os botões anteriores continuam acessíveis no painel de ações. Os controles de vida de ambos os participantes foram preservados.

## 2. Comparação da quantidade de cliques

A contagem considera a carta e o alvo à vista, com as escolhas de posicionamento já definidas. A autorização do outro jogador, quando exigida, acrescenta a mesma confirmação.

| Operação | Fluxo anterior | Fluxo atual |
| --- | ---: | --- |
| Mão → slot vazio | 3 cliques | 2 cliques ou 1 gesto de arraste |
| Mover entre slots | 3 cliques | 2 cliques ou 1 gesto de arraste |
| Enviar ao cemitério, à mão ou ao deck | 2 cliques | 2 cliques diretamente na mesa ou 1 gesto de arraste |
| Comprar 1 carta | 1 clique | 1 clique |
| Comprar 5 cartas | 5 cliques | Preencher a quantidade e confirmar uma vez |
| Enviar 3 cartas ao cemitério próprio | 6 cliques | 5 cliques pelo modo de grupo |
| Consultar rapidamente no desktop | 1 clique | 0 cliques por hover, ou 1 para fixar |

## 3. Drag and drop

O arraste usa o mouse e destaca origem, destinos disponíveis e slots ocupados. O navegador controla o gesto e envia o destino ao terminar um drop válido. Soltar fora da mesa ou sobre um slot ocupado cancela a ação. O servidor continua validando e aplicando o comando. A representação arrastada é a mesma carta ou o mesmo verso que o jogador já vê.

## 4. Menu contextual

O botão direito abre o menu no desktop. Em celulares, pressionar sem deslocar o dedo abre o menu. O deslocamento do dedo cancela essa abertura e mantém a rolagem. O menu apresenta as ações pertinentes à zona e as opções de posição do deck. É limitado ao viewport e fecha por toque ou clique fora, pelo botão de fechar ou por Escape no desktop.

## 5. Movimentação por seleção e clique

Selecionar uma carta destaca slots vazios e outros destinos acessíveis. Um clique ou toque no destino envia `Move` diretamente. Campo, mão, deck, cemitério e lado de destino continuam representados na mesa. O estado de face e posição da carta no campo é mantido ao selecioná-la, com alteração disponível nos controles existentes. Cartas da mão usam as opções iniciais anteriores e o seletor de posição no deck permanece disponível. O jogador pode cancelar a seleção ou selecionar outra carta.

## 6. Visualização detalhada

A imagem ocupa a região esquerda ou o painel móvel com a proporção original. Nome, tipo, ATK, DEF, nível e texto armazenado aparecem abaixo. A prévia de desktop usa a projeção pública ou própria vigente e não substitui uma seleção fixada. No celular, toque na carta para selecioná-la e use `Detalhes da carta` ou toque na mesma carta novamente. Abrir a carta pelo menu contextual também mostra os detalhes. Cartas de inspeções e visualizações autorizadas podem abrir a mesma apresentação.

## 7. Apresentação da mão

As imagens da própria mão ficaram maiores e mais espaçadas. A faixa tem rolagem horizontal para mãos longas. Os espaços do campo mantêm sua geometria, inclusive com cartas em defesa.

## 8. Ações múltiplas

Comprar várias cartas solicita uma quantidade explícita. Se faltarem cartas, nenhuma sai do deck. O modo de seleção em grupo é opcional, realça as cartas e exibe a contagem. Aceita seleção de uma zona de origem e movimento para um destino comum de mão, cemitério ou deck. No deck, o grupo mantém a ordem de seleção e entra como bloco no topo, meio ou fundo.

O servidor prepara as listas de origem e destino antes de publicar a alteração. Referências duplicadas ou indisponíveis, origens diferentes e destinos de campo para grupos são rejeitados. Aprovação de um grupo exige que todas as cartas e revisões ainda correspondam ao pedido.

## 9. Privacidade e permissões

As novas interfaces usam os mesmos comandos sequenciados, o mesmo vínculo à partida e a mesma validação de permissão. Pedidos de grupo mostram quantidade, zonas e ordem das cartas. Só os nomes já visíveis ao destinatário aparecem nessa lista. Cartas ocultas têm verso e rótulo genérico no campo, no arraste, no menu e na prévia. Encerrar uma visualização autorizada remove seus detalhes da interface.

Os novos textos usam português e inglês, inclusive os resumos de compra e movimento coletivo. Nomes e descrições do catálogo continuam originais.

## 10. Testes automatizados

Restore e builds Debug e Release concluídos, com zero avisos e erros. A suíte passou com **147 de 147 testes** em cada configuração, incluindo os 144 anteriores, os 1.080 passos de invariantes por execução e três novos testes de integração.

Os novos testes cobrem compra com saldo suficiente e insuficiente, preservação das instâncias e da ordem, rejeição integral por origem mista ou referência obsoleta, autorização adversária e visibilidade da solicitação.

## 11. Validação funcional

Os 23 cenários anteriores e o novo cenário de interações passaram no Edge. A regressão cobriu português e inglês, solicitações individuais, aprovação, recusa, cancelamento, consentimento geral e revogação, perda de conexão, reconexão e log. O novo cenário usou arraste real com mouse, seleção e cancelamento por teclado, compra e movimentação em grupo, detalhes autorizados e toque emulado. Conferiu oito resoluções, sem extrapolação horizontal do tabuleiro nem sobreposição de cartas em defesa.

O roteiro móvel complementar também passou. Dois jogadores usaram os controles anteriores por toque emulado, com checagens em retrato, paisagem e zoom de 200%.

| Evidência | Capturas |
| --- | --- |
| Arraste e disposição da mão | [Arraste](tarefa-11-02-capturas/arraste.png), [mão](tarefa-11-02-capturas/mao.png) |
| Imagem e atributos | [Detalhes no desktop](tarefa-11-02-capturas/detalhes.png), [prévia por hover](tarefa-11-02-capturas/previa.png), [detalhes por toque](tarefa-11-02-capturas/detalhes-mobile.png), [visualização autorizada](tarefa-11-02-capturas/detalhe-autorizado.png) |
| Menus contextuais | [Desktop](tarefa-11-02-capturas/menu-desktop.png), [retrato](tarefa-11-02-capturas/menu-retrato.png), [paisagem](tarefa-11-02-capturas/menu-paisagem.png) |
| Movimentação coletiva | [Seleção múltipla](tarefa-11-02-capturas/selecao-multipla.png) |

## 12. Limitações conhecidas

O modelo persistido fornece tipo, ATK, DEF, nível, descrição e imagem. Subtipo e atributo elemental não estão armazenados, de modo que não são apresentados como se fossem dados do catálogo. A movimentação em grupo usa um destino comum fora do campo. O arraste requer mouse em ambiente desktop. Os testes móveis usam emulação do Edge.

## 13. Estado final do Git e do banco definitivo

O SHA-256 do banco definitivo permaneceu idêntico ao inicial. Os bancos temporários usados no navegador passaram por `integrity_check` e `foreign_key_check` e contêm as sete migrations atuais. `git diff --check` passou. A branch `Codex` manteve o HEAD, o índice e as alterações locais anteriores. A tarefa foi concluída sem commit ou push.

## 14. Conclusão

As jogadas individuais ganharam caminhos diretos e as ações coletivas mantêm validação e execução integral no servidor. As novas interações convivem com os fluxos de autorização, privacidade, log e reconexão do duelo manual.
