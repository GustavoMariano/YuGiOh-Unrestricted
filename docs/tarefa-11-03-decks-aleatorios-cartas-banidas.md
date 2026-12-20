# Tarefa 11.3 · Geração aleatória de decks e zona de cartas banidas

## 1. Funcionalidades implementadas

O gerenciamento de decks permite montar um deck aleatório a partir de uma composição informada. Cada participante do duelo tem uma zona pública de cartas banidas, separada do cemitério.

## 2. Interface do gerador aleatório

Em `Seus decks`, o botão `Gerar deck aleatório` abre o formulário de nome opcional e das quatro quantidades. O total é atualizado enquanto o jogador preenche os campos. A geração usa o nome padrão do fluxo manual se o campo de nome estiver vazio.

## 3. Estratégia de seleção de cartas distintas

O gerador embaralha os identificadores elegíveis em cada categoria e extrai a quantidade solicitada sem reposição. As categorias são disjuntas e cada carta entra com uma cópia. A seleção tem como fonte o catálogo SQLite existente.

## 4. Validação de categorias e disponibilidade

Tipo e nível armazenados separam os monstros de até quatro estrelas, os monstros acima de quatro estrelas, as magias e as armadilhas. Monstros sem nível ou com nível negativo ficam fora da seleção. Quantidades individuais podem ser zero e a soma respeita o limite de 50 cartas.

Quando uma categoria tem menos cartas distintas que o solicitado, o formulário indica a categoria e informa os dois números. Nenhuma parte do deck é gravada.

## 5. Integração com decks existentes

A mesma transação verifica propriedade e o limite de três decks antes de gravar o novo deck e sua composição. O resultado abre no editor normal, onde é possível renomear, adicionar e remover cartas e ajustar cópias. As regras de edição manual e o congelamento da composição ao iniciar a partida continuam em vigor.

## 6. Organização visual da zona de banidas

A contagem aparece junto aos controles de cada participante, sem acrescentar colunas à grade do campo. Abrir a zona exibe as cartas com nome e miniatura. A mesma ficha ampliada mostra os atributos e a descrição. O desktop oferece prévia por hover e o celular abre os detalhes por toque.

## 7. Movimentações e interações

A zona serve de origem e destino para as ações individuais e coletivas. O jogador pode usar os botões, o menu contextual, a seleção seguida de clique ou toque no destino e, no desktop, o arraste. Os movimentos coletivos exigem uma origem e um destino comuns. Ao sair da zona de banidas, a carta segue o comportamento de visibilidade da zona de destino.

## 8. Privacidade e permissões

As duas projeções recebem os dados da carta depois de uma movimentação válida para a zona. Pedidos pendentes usam as referências e a visibilidade da zona de origem. Movimentações envolvendo a zona do outro jogador seguem o consentimento geral, a solicitação individual e a revalidação de referências. O servidor rejeita comandos para virar uma carta banida para baixo.

## 9. Integridade do runtime

A zona usa a representação em memória do tabuleiro. O novo identificador vem depois dos existentes. Movimentações preservam a instância, o assento de origem, as revisões e a sequência e atualizam o controlador conforme o destino. O log compartilhado mantém a ordem e descreve autor, origem, destino, quantidade e resultado pelas estruturas existentes.

## 10. Internacionalização

O formulário, a zona, as ações, os pedidos e seus eventos públicos estão em português brasileiro e inglês. Os nomes e as descrições do catálogo mantêm o texto armazenado.

## 11. Testes automatizados

Restore e builds Debug e Release concluídos, com zero avisos e erros. Em cada configuração, **151 de 151 testes passaram**, incluindo os 147 anteriores e quatro novos testes de integração. Os 1.080 passos de invariantes por execução agora exercitam a nova zona e conferem suas projeções públicas.

A integração cobre a composição de 20, 5, 9 e 6 cartas, categorias com zero, níveis armazenados, ausência de duplicatas, limites, falhas sem gravação parcial, edição, propriedade e uso em partida. No duelo, cobre movimentos individuais e coletivos, privacidade dos pedidos, aprovação, recusa, cancelamento, referências obsoletas, consentimento geral, revogação, reconexão e log nos dois idiomas.

## 12. Validação funcional

O roteiro específico no Edge gerou decks pelo formulário, conferiu a mensagem de disponibilidade, abriu o editor e iniciou um duelo com os decks gerados. Verificou envio por arraste e em grupo, consulta por hover e toque, menu contextual e transferência adversária após aprovação. A geometria do tabuleiro e do formulário foi validada nas oito resoluções de referência.

Na rodada final do Edge, passaram os 23 cenários de regressão, os dois roteiros complementares anteriores e o novo roteiro. Antes da repetição, a checagem de restauração de rolagem do editor excedeu o tempo de espera e interrompeu a limpeza dos dados esperados pelo cenário seguinte. Os dois cenários passaram na rodada final.

| Evidência | Captura |
| --- | --- |
| Formulário com a composição 20, 5, 9 e 6 | [Gerador preenchido](tarefa-11-03-capturas/gerador-preenchido.png) |
| Composição exibida no editor normal | [Deck gerado](tarefa-11-03-capturas/deck-gerado.png) |
| Categoria com menos cartas do que o solicitado | [Disponibilidade insuficiente](tarefa-11-03-capturas/disponibilidade-insuficiente.png) |
| Zona e prévia para o jogador que controla as cartas | [Perspectiva do controlador](tarefa-11-03-capturas/banidas-controlador.png) |
| Contagem e detalhes públicos no celular emulado | [Perspectiva do adversário](tarefa-11-03-capturas/banidas-adversario.png) |

## 13. Limitações conhecidas

Como na criação manual, um deck vazio pode ser editado, e precisa ter ao menos uma carta para entrar em um duelo. A validação por toque usa a emulação do Edge.

## 14. Estado final do Git e do banco definitivo

O SHA-256 do banco definitivo permaneceu idêntico ao inicial. Os bancos temporários dos roteiros funcionais passaram por `integrity_check` e `foreign_key_check` e contêm as sete migrations atuais. `git diff --check` passou. O HEAD, o índice e as alterações locais anteriores foram preservados na branch `Codex`. A tarefa foi realizada sem commits ou push.

## 15. Conclusão

O jogador pode gerar e editar a composição solicitada e movimentar cartas públicas entre o banimento e as outras zonas com os mesmos controles e permissões do duelo.
