# Tarefa 11.5 · Administração, importação e atualização do catálogo

## Resumo executivo

A página de importação usa privilégios administrativos persistidos. Arquivos e textos colados passam pela mesma validação e gravação agrupada. A reimportação corrige cartas por ID externo e mantém os vínculos com decks. As fichas do catálogo e do duelo exibem raça, subtipo e atributo elemental, conforme os dados da carta.

## Estado inicial

A autorização usava os GUIDs de `Catalog:OperatorIds`. A página aceitava o arquivo `NewCards.json` por um componente Blazor Server. A escrita agrupada pulava IDs já cadastrados. O modelo já distinguia os valores numéricos nulos, zero e `-1`, mas não armazenava raça nem atributo.

## Migrations e integridade

A migration `20261221024323_AdminCatalogMetadata` acrescenta `Users.IsAdmin` como booleano obrigatório com padrão `false` e `Cards.Race` e `Cards.Attribute` como textos opcionais. O índice filtrado de ID externo, os GUIDs, as chaves estrangeiras, as sessões e as credenciais são preservados. A checagem de inicialização usa a nova versão do schema.

## Administração e transição

A política `CatalogAdmin` verifica uma sessão ativa e o valor persistido de `IsAdmin`. Ela controla o link de navegação, o acesso à página e o POST. Antes de gravar, o serviço volta a verificar a sessão e o privilégio na mesma transação SQLite da importação. Revogações passam a valer para as próximas operações, inclusive para sessões abertas. Uma página já aberta atualiza o acesso na próxima navegação ou recarga.

A lista `Catalog__OperatorIds` foi desativada como fonte de autorização. Para a transição, confira os GUIDs previamente autorizados na configuração de implantação, confirme que ainda devem ter acesso e conceda o privilégio a cada GUID verificado na base migrada. Remova a configuração antiga depois da conferência. A inicialização avisa se ainda encontrar a configuração antiga, sem repetir seus valores. Nenhuma conta recebe privilégios automaticamente.

### Conceder ou revogar acesso

Use uma conexão administrativa com a base pretendida. Primeiro confirme o GUID da conta e, em seguida, vincule o valor como parâmetro `$id` no cliente SQLite. O exemplo usa parâmetros vinculados para o apelido e o GUID.

```sql
SELECT Id, Nickname, IsAdmin FROM Users WHERE Nickname = $nickname;

-- Concessão
UPDATE Users SET IsAdmin = 1 WHERE Id = upper($id);

-- Revogação
UPDATE Users SET IsAdmin = 0 WHERE Id = upper($id);

-- Conferência
SELECT Id, Nickname, IsAdmin FROM Users WHERE Id = upper($id);
```

Execute somente o UPDATE desejado. O cadastro e o login não recebem privilégios via dados do formulário.

## Envio por arquivo e por texto

O administrador escolhe, substitui ou remove um arquivo com extensão `.json` e vê seu nome e tamanho. Também pode colar e limpar JSON multilinha. A importação começa ao pressionar o botão correspondente. Durante o envio, os dois formulários ficam desabilitados.

Ambos enviam o JSON UTF-8, com ou sem BOM, no corpo de um POST HTTP de mesma origem. O token antiforgery segue no cabeçalho. O conteúdo colado é convertido em bytes pelo navegador só no envio. A aplicação limita cada corpo a **10.000.000 bytes** no endpoint e na leitura, inclusive quando o tamanho não é informado. Os limites globais de formulários e do SignalR foram preservados.

## Inserção, atualização e campos opcionais

O importador lê o array `data` e ignora propriedades adicionais. ID externo positivo, nome e tipo reconhecido são obrigatórios. Um documento inválido, sem `data` ou com coleção vazia é rejeitado. Em um documento válido, registros inválidos são ignorados e contabilizados com posição e ID quando disponível. O resumo mostra até 20 ocorrências individuais e a contagem restante.

O primeiro registro válido de cada ID prevalece. As repetições válidas seguintes contam como duplicatas. Os lotes de até 128 registros consultam apenas os IDs envolvidos e escrevem as mudanças com SQL agrupado e parametrizado. As escritas acontecem em uma transação que também protege importações concorrentes. A atualização preserva o GUID, e cartas equivalentes contam como inalteradas.

| Campo | Política |
| --- | --- |
| ATK, DEF e nível | Ausência preserva o valor aplicável. Nulo explícito limpa o valor. Números inteiros são preservados, inclusive zero. |
| Raça, subtipo e atributo | Ausência ou texto em branco preserva o valor aplicável. Nulo explícito limpa o campo. |
| Descrição | Ausência, nulo ou texto em branco preserva a descrição existente. Texto preenchido mantém Unicode e quebras de linha. |
| Imagem | Usa apenas `card_images[0].image_url` com URL HTTP ou HTTPS absoluta e sem credenciais. Ausência ou URL inválida preserva a imagem anterior. |
| Mudança de categoria | Metadados específicos da categoria anterior são limpos quando incompatíveis. Magias e armadilhas mantêm seu subtipo e ficam sem atributos de combate ou atributo elemental. |

Campos opcionais com formato incompatível tornam o registro inválido, com tratamento tolerante para a coleção de imagens. Cada registro representa uma única carta, usando seu próprio ID externo. URLs são armazenadas sem baixar as imagens.

## Tipos, tokens e valores de combate

As variantes suportadas são classificadas em Monster, Spell e Trap. Token é reconhecido explicitamente como Monster. Os seis tokens do catálogo real foram mapeados com raça e com ATK, DEF, nível e atributo ausentes. Tipos desconhecidos são contabilizados como inválidos.

Os valores **`-1` foram preservados** no SQLite e na projeção. ATK e DEF iguais a `-1` são exibidos como `?`. Zero continua a aparecer como `0`. Não foi necessário fallback.

## Apresentação e privacidade

O componente compartilhado de atributos diferencia raça de subtipo. Catálogo e editor usam a ficha normal de detalhes. No duelo, a ficha ampliada e os fluxos de hover, toque e consulta autorizada usam a projeção já disponível. Cartas ocultas não recebem os atributos na projeção adversária. Uma atualização do catálogo não altera snapshots de duelos iniciados. Os rótulos e mensagens estão em português e inglês. Os dados importados mantêm seu texto original.

## Arquivos principais

| Área | Arquivos |
| --- | --- |
| Administração | `User.cs`, `GameDbContext.cs`, `SessionStore.cs`, `CatalogAdminHandler.cs`, `AuthenticationSetup.cs` e `MainLayout.razor` |
| Importação | `CatalogEndpoints.cs`, `CatalogJson.cs`, `CatalogImportResult.cs`, `CardService.cs`, `ImportCards.razor` e `catalog-import.js` |
| Cartas e duelos | `Card.cs`, `CardAttributes.razor`, `DeckBuilder.razor`, `DuelCardDetails.razor`, `DuelProtocol.cs` e `DuelBoard.cs` |
| Persistência | Migration, designer e snapshot do EF Core |
| Validação | Testes de importação, autorização, migrations e privacidade, mais o roteiro funcional do Edge |

## Testes e compatibilidade

Restore e builds Debug e Release concluídos sem avisos ou erros. A validação automatizada inclui bancos antigos e novos, a migração sem perda de vínculos, revogação administrativa, antiforgery, UTF-8 com BOM, Unicode e quebras de linha, campos ausentes e nulos, limite de 10 MB com e sem tamanho informado, reimportação, concorrência, rollback entre lotes e privacidade dos snapshots do duelo.

O lote sintético de **1.007 cartas e 2.197.580 bytes** foi importado por arquivo. Ao colar o mesmo conteúdo, as 1.007 cartas foram contabilizadas como inalteradas. A importação de nove registros modificados atualizou somente esses registros e preservou o GUID e o vínculo da carta incluída em um deck.

O arquivo real disponível no ambiente, também com **1.007 cartas e 2.197.580 bytes**, foi importado sem registros inválidos ou duplicatas. A segunda importação por arquivo contabilizou as 1.007 cartas como inalteradas. A validação comparou os campos mapeados de todos os IDs com o SQLite temporário. O arquivo real ficou fora do repositório.

Passaram **171 testes em Debug e 171 em Release**, preservando os 157 casos anteriores. Os testes de migração confirmaram a aplicação das oito migrations, incluindo atualização e reversão em bancos temporários, e os testes de duelo mantiveram os 1.080 passos de invariantes por execução. O Edge aprovou os 23 cenários de regressão e quatro roteiros complementares de catálogo, posicionamento, gestos e navegação móvel.

## Evidências, limitações e problemas encontrados

O pacote [tarefa-11-05-capturas.zip](tarefa-11-05-capturas.zip) contém dez imagens. Inclui a navegação administrativa e comum, seleção de arquivo, texto colado, resultados da primeira importação, reimportação, atualização, detalhes com atributos e `?`, e validação em celular emulado.

Durante a validação, a seleção prematura podia ser perdida antes da inicialização do Blazor. Os controles passaram a ser liberados quando a página fica interativa, mantendo a submissão em HTTP. A comparação de schema passou a conferir a definição das colunas aditivas pelo SQLite, pois o `ALTER TABLE` acrescenta essas colunas em uma ordem diferente da do script de criação do EF Core.

O toque foi validado com emulação no Edge. A migration e o catálogo foram testados em bancos isolados. O SQLite definitivo manteve o SHA-256 inicial e a migration não foi aplicada nele. As verificações de integridade e de chaves estrangeiras nos bancos temporários e `git diff --check` passaram. Nenhum commit ou push foi realizado.

## Checklist de aceitação

- [x] `IsAdmin` obrigatório e persistido, com padrão falso e concessão explícita.
- [x] Administradores acessam e importam. Sessões revogadas, usuários comuns e visitantes são impedidos.
- [x] Arquivo JSON e texto colado funcionam com a mesma lógica e comportam o volume real.
- [x] Novas cartas são inseridas e existentes atualizadas, preservando GUIDs, vínculos e unicidade.
- [x] Raça, subtipo e atributo são persistidos e exibidos nas fichas aplicáveis.
- [x] Tokens e os valores nulo, zero e `-1` são tratados conforme a decisão aprovada.
- [x] Campos opcionais e propriedades adicionais são tratados. A transação e a escrita em lotes foram preservadas.
- [x] A interface em português e inglês foi validada no desktop e no celular emulado.
- [x] O relatório e o pacote de evidências foram produzidos.
- [x] Os testes anteriores e os novos passaram. A regressão funcional cobriu conta, catálogo, decks, permissões, privacidade, reconexão e log. A tarefa ficou restrita à administração e importação do catálogo e à exibição dos seus campos.
