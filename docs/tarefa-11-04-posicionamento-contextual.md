# Tarefa 11.4 · Posicionamento contextual no duelo

## 1. Regras aprovadas e implementadas

As ações partem da zona atual e seguem as regras do destino. A posição inicial depende do slot escolhido, independentemente do tipo da carta. O servidor valida as mesmas condições para todos os comandos.

## 2. Novo fluxo de posicionamento

O jogador seleciona a carta e escolhe o destino. Se esse destino exigir uma escolha, um menu aparece próximo ao slot. Cancelar o menu deixa as cartas e o log intactos. Clique, toque, arraste com mouse, menu contextual e painel de ações usam o mesmo fluxo.

## 3. Menus contextuais por zona

| Destino | Escolha |
| --- | --- |
| M1 a M5 | **Invocar** coloca a carta para cima, na vertical. **Posicionar** coloca a carta para baixo, na horizontal. |
| MA1 a MA5 | **Ativar** coloca a carta para cima. **Preparar** coloca a carta para baixo. Ambas mantêm a carta na vertical. |
| Campo | A carta entra diretamente, para cima e na vertical. |
| Deck | Topo, meio ou fundo, conforme a origem. A partir do cemitério ou da zona de Campo, a carta retorna diretamente ao topo. |

A reorganização entre slots da mesma categoria e do mesmo lado conserva a posição atual. Slots ocupados ficam indisponíveis. Monstros ainda podem ser virados e ter a orientação alterada. Magias e armadilhas no campo podem ser viradas e permanecem na vertical.

## 4. Determinação do participante de destino

Mão, slots de campo e deck pertencem ao executor. Cemitério e banidas pertencem ao controlador atual da carta, que é o jogador do lado de origem da movimentação. A compra no deck adversário entrega as cartas à mão do executor após a autorização necessária. O servidor rejeita um lado incompatível.

## 5. Comportamento da zona de Campo

Cada lado tem uma posição independente. A carta fica para cima e na vertical. As ações são enviar ao cemitério do controlador, pegar para a mão do executor e retornar ao topo do deck do executor. A consulta de detalhes continua disponível.

## 6. Ações disponíveis no cemitério

O tabuleiro mostra a identificação e a contagem de cada cemitério. Ambos podem consultar as listas e os detalhes das cartas, sempre públicas. Cada carta oferece quatro ações de jogo.

1. Pegar para minha mão.
2. Colocar no meu campo.
3. Retornar ao topo do meu deck.
4. Banir carta.

## 7. Passagem obrigatória pelo cemitério antes do banimento

O cemitério é a única origem válida para banir cartas individualmente ou em grupo. Enviar ao cemitério e banir são comandos independentes, cada um com validação, autorização quando aplicável e registro público próprio.

## 8. Restrições da zona de banidas

As cartas banidas ficam públicas para consulta até o fim do duelo. Permanecem na contagem do runtime. A lista e a ficha ampliada ficam disponíveis nos dois lados e os comandos de manipulação são rejeitados pelo servidor, inclusive sob consentimento geral.

## 9. Simplificação dos controles

O menu e o painel mostram as ações válidas para a origem. A mesa destaca os destinos possíveis para a carta ou o grupo. As escolhas antecipadas de face, orientação e lado foram substituídas pelas opções que aparecem quando necessárias.

## 10. Permissões e privacidade

Solicitações mantêm o executor, o controlador, a referência, as zonas e o posicionamento. Aprovar não muda o executor. O servidor revalida a operação antes de aplicá-la, e cartas ocultas mantêm a privacidade enquanto a ação está pendente. Os textos e o log continuam disponíveis em português brasileiro e inglês.

## 11. Testes automatizados

Restore concluído. Os builds Debug e Release passaram com zero avisos e erros. Em cada configuração, passaram 157 testes, incluindo os 151 anteriores e seis novos casos. Atualizamos as expectativas afetadas pelas regras aprovadas e preservamos os 1.080 passos de invariantes por execução.

Os testes cobrem as quatro posições iniciais, a reorganização, a independência do tipo da carta, a ocupação do Campo, a diferença entre dono e controlador, a compra para o executor, autorizações e banimento individual e em grupo. As invariantes também verificam a visibilidade pública, as orientações fixas e a conservação das instâncias.

## 12. Evidências no navegador

O Edge aprovou os 23 cenários de regressão e os três roteiros complementares adaptados. As verificações cobriram mouse, teclado e toque emulado, os dois idiomas e as oito resoluções de referência. O fluxo contextual confirmou a ausência de movimentação ao cancelar ou soltar em um destino incompatível, a preservação da posição ao reorganizar, a consulta pública e a passagem pelo cemitério.

| Evidência | Captura |
| --- | --- |
| Escolhas para um slot de monstro | [Invocar e Posicionar](tarefa-11-04-capturas/menu-monstros.png) |
| Escolhas para um slot de magia ou armadilha | [Ativar e Preparar](tarefa-11-04-capturas/menu-magias-armadilhas.png) |
| Ações da carta no cemitério | [Cemitério](tarefa-11-04-capturas/cemiterio.png) |
| Carta e saídas permitidas na zona de Campo | [Zona de Campo](tarefa-11-04-capturas/zona-de-campo.png) |
| Consulta de carta banida | [Controlador no desktop](tarefa-11-04-capturas/banidas-controlador.png), [adversário no celular emulado](tarefa-11-04-capturas/banidas-adversario.png) |

## 13. Limitações conhecidas

As verificações de toque foram realizadas por emulação no Edge. O arraste é oferecido no desktop com mouse.

## 14. Estado final do Git e do banco definitivo

O SHA-256 do SQLite definitivo permaneceu igual ao inicial. Os bancos temporários passaram em `integrity_check` e `foreign_key_check` e aplicaram as sete migrations existentes. O HEAD e o índice da branch `Codex` foram preservados. `git diff --check` passou. Nenhum commit ou push foi realizado.
