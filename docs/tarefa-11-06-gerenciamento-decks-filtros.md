# Tarefa 11.6 · Gerenciamento de decks, filtros e ordenação

## Alterações

- **Exclusão de decks.** O botão **Excluir** fica ao lado de **Abrir** e apresenta confirmação. O POST protegido valida a propriedade, e a cascata do SQLite exclui a composição junto com o deck. As cartas do catálogo e os snapshots em memória são preservados. A listagem atualizada libera uma das três vagas.
- **Editor.** A busca combina nome, categoria, nível, ATK e seis ordenações. Os limites de ATK incluem o início e excluem o fim. Os filtros numéricos ficam habilitados em **Monstro** e **Todas**. Em **Todas**, os monstros correspondentes precedem magias e armadilhas. A ordenação numérica coloca primeiro monstros com o valor definido. Pontuações `-1` ou nulas ficam no grupo de monstros sem valor definido. Nível nulo fica fora dos intervalos.
- **Navegação.** A consulta é ordenada antes de paginar. Aplicar os controles pelo botão de busca volta à primeira página. **Limpar filtros** restaura os controles padrão, e os links de detalhes e edição preservam os filtros e o deck aberto. **Fechar** permanece em uma linha no modal móvel.

## Validação

Builds sem avisos ou erros. **174 testes passaram em Debug e 174 em Release**, incluindo três novos casos sobre exclusão, autorização, integridade, snapshots e consulta paginada. O roteiro focado do Edge confirmou exclusão e cancelamento, composição preservada ao filtrar, reinício da paginação, controles numéricos e detalhes em português no celular.

As interações móveis foram verificadas por emulação no Edge. A integridade e as chaves estrangeiras do SQLite temporário foram verificadas. O SHA-256 do banco definitivo permaneceu igual e `git diff --check` passou. Não houve benchmark, commit ou push.

## Capturas essenciais

- [Filtros e paginação](tarefa-11-06-capturas/filtros-paginacao.png)
- [Detalhes no celular](tarefa-11-06-capturas/detalhes-mobile.png)
- [Confirmação de exclusão](tarefa-11-06-capturas/confirmar-exclusao.png)
