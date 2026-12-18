# Tarefa 04 · Integridade do banco de dados

## 1. Resumo executivo

O SQLite passou a garantir código único de partida, dois assentos distintos por sala, usuário existente por participante, composição única por par deck/carta e identificador externo único para cartas que o possuem. A nova migration preserva registros válidos e interrompe a atualização inteira quando encontra dados incompatíveis. A aplicação mantém as autorizações da Tarefa 03 e serializa as alterações de deck que dependem de uma leitura prévia.

## 2. Estado inicial

Branch `Codex` em `74289e6` (`Codex 03`), em alinhamento com `origin/Codex`, com working tree e índice limpos. A suíte anterior passou com 62 testes em Debug. A solução usa .NET SDK 10.0.405, runtime 10.0.16, EF Core 10.0.16, SQLite, Blazor Server e SignalR.

O inventário foi feito a partir da auditoria original, dos três relatórios anteriores, do código de persistência, das cinco migrations e de um SQLite sintético criado até `20261218032953_SecureAccountSessions`. [Auditoria de persistência](../../YuGiOh-Unrestricted_Audit_V1/11_DATABASE_AND_PERSISTENCE.md) · [Tarefa 01](tarefa-01-modernizacao.md) · [Tarefa 02](tarefa-02-autenticacao-seguranca.md) · [Tarefa 03](tarefa-03-autorizacao-permissoes-privacidade.md).

## 3. Problemas confirmados

- `MatchPlayers` tinha FK para `Matches` e `UserId` obrigatório em `TEXT`, mas sem FK para `Users`. `Matches.Code` não era único. Nenhuma restrição física identificava assento, vedava membros duplicados ou limitava a sala a dois membros.
- A composição podia ter duas linhas para o mesmo deck e a mesma carta, além de quantidade zero, negativa ou fracionária por gravação fora da aplicação. Em conexões separadas, `DeckService` consultava limites e depois gravava sem uma transação que cobrisse a leitura.
- O importador consultava o catálogo antes de salvar cada lote. Duplicatas no mesmo arquivo ou em importações concorrentes escapavam dessa verificação, e `Cards.CardId` externo não tinha índice único.
- `Cards.CardId` tinha `DEFAULT 0` físico desde a segunda migration. `Users.CredentialVersion` e `Users.RequiresPasswordReset` também tinham defaults físicos de backfill sem correspondência no snapshot. A divergência persistia mesmo com `HasPendingModelChanges()` retornando falso.
- A FK de proprietário e a FK de sessão já existiam. A aplicação não fixava explicitamente `Foreign Keys=True` em toda conexão configurada. O login removia sessões vencidas em um comando separado da transação de gravação da nova sessão.
- A cascata de `Cards` podia apagar cartas de decks ao excluir um item do catálogo compartilhado. A tabela de sessões não tinha `CHECK` para a representação de datas e versões.

## 4. Inventário completo das tabelas

Tipos e colunas a seguir refletem o SQLite migrado. `?` indica `NULL` permitido. Todas as outras colunas são `NOT NULL`, incluindo as chaves primárias. As PKs de domínio são `Id TEXT`, com autoíndice único SQLite. Os GUIDs são armazenados em `TEXT`. As colunas de domínio finais não têm `DEFAULT` SQL. Valores iniciais do CLR continuam preenchidos pelo código, como o GUID de uma carta e `DeckCard.Count = 1`.

| Tabela e finalidade | Colunas físicas | Chaves, índices e constraints finais |
| --- | --- | --- |
| `Users` — identidade e credencial | `Id TEXT`, `Nickname TEXT`, `PasswordHash TEXT`, `RequiresPasswordReset INTEGER`, `CredentialVersion TEXT` | PK `Id`, índice único em `Nickname` com collation padrão `BINARY`. `CHECK` para `Id` canônico e não vazio, nickname não vazio após `trim` e versão canônica com flag 0/1. Versão zero admitida durante reset pendente |
| `UserSessions` — sessões válidas, vencidas ou revogadas | `Id TEXT`, `UserId TEXT`, `CredentialVersion TEXT`, `ExpiresAtUtc TEXT`, `RevokedAtUtc TEXT?` | PK `Id`, FK `UserId`, índices em `UserId` e `ExpiresAtUtc`. `CHECK` de GUID canônico não vazio para `Id` e versão, além da representação temporal em ambas as datas |
| `Cards` — catálogo compartilhado | `Id TEXT`, `CardId INTEGER`, `Name TEXT`, `Type INTEGER`, `Attack INTEGER?`, `Defense INTEGER?`, `Level INTEGER?`, `Description TEXT`, `ImageUrl TEXT` | PK `Id`, índice único parcial em `CardId > 0`, `CHECK` de `CardId` inteiro entre zero e `int.MaxValue` e `Type` pertencente ao enum persistido 0/1/2. Zero representa ausência de ID externo em registros legados ou inserções explícitas |
| `Decks` — deck privado de um usuário | `Id TEXT`, `UserId TEXT`, `Name TEXT` | PK `Id`, FK e índice em `UserId`. Nomes podem se repetir |
| `DeckCards` — quantidade de uma carta em um deck | `Id TEXT`, `DeckId TEXT`, `CardId TEXT`, `Count INTEGER`, `Position INTEGER` | PK `Id`, FKs `DeckId` e `CardId`, índice em `CardId`, índice único `(DeckId, CardId)`, `CHECK` de `Count` inteiro de 1 a `int.MaxValue`. `CardId` aqui é o GUID de `Cards.Id` |
| `Matches` — registro de sala | `Id TEXT`, `Code TEXT`, `Turn INTEGER` | PK `Id`, `IX_Matches_Code` único e `CHECK` de seis caracteres hexadecimais ASCII maiúsculos. `Turn` permanece um campo da estrutura existente |
| `MatchPlayers` — relação de usuários admitidos em sala | `Id TEXT`, `MatchId TEXT`, `UserId TEXT`, `Seat INTEGER`, `Nickname TEXT` | PK `Id`, FKs `MatchId` e `UserId`, índice em `UserId`, índices únicos `(MatchId, Seat)` e `(MatchId, UserId)`, `CHECK` `Seat IN (1,2)`. `Nickname` é o valor histórico gravado, e o roster usa o nickname atual de `Users` |
| `__EFMigrationsHistory` — migrations aplicadas | `MigrationId TEXT`, `ProductVersion TEXT` | PK `MigrationId`, sem FK ou default. Uma linha por versão aplicada |
| `__EFMigrationsLock` — coordenação entre migradores EF SQLite | `Id INTEGER`, `Timestamp TEXT` | PK `Id`, sem FK ou default. Tabela operacional do provedor. O bloqueio é liberado ao sair da atualização normal |

## 5. Relacionamentos e comportamentos de exclusão

| Dependente → principal | Antes | Agora | Consequência |
| --- | --- | --- | --- |
| `Decks.UserId` → `Users.Id` | `CASCADE` | `CASCADE` | Deck privado acompanha a exclusão autorizada do usuário |
| `DeckCards.DeckId` → `Decks.Id` | `CASCADE` | `CASCADE` | Composição pertence ao deck |
| `DeckCards.CardId` → `Cards.Id` | `CASCADE` | `RESTRICT` | Carta referenciada no catálogo é protegida contra exclusão que alteraria a composição de terceiros |
| `UserSessions.UserId` → `Users.Id` | `CASCADE` | `CASCADE` | Sessões pertencem à conta e deixam de existir ao excluí-la |
| `MatchPlayers.MatchId` → `Matches.Id` | `CASCADE` | `CASCADE` | Vínculo de assento só tem significado com a sala |
| `MatchPlayers.UserId` → `Users.Id` | Sem FK | `RESTRICT` | Preserva a autoria e o roster de salas registradas. Para excluir uma conta com vínculo é necessário tratar suas salas primeiro |

Todas as FKs são obrigatórias e usam `ON UPDATE NO ACTION`. `SET NULL` não se aplica a relações que exigem pai. FKs representam existência do pai. `SessionStore` continua verificando a igualdade da versão com a credencial atual porque uma sessão antiga pode persistir legitimamente com versão revogada. Os testes executam exclusões reais no SQLite e confirmam que uma restrição aborta também as cascatas da mesma instrução. [Regras de chave estrangeira do SQLite](https://www.sqlite.org/foreignkeys.html).

## 6. Comparação entre modelo EF Core, snapshot e schema físico

| Ponto comparado | Modelo e snapshot iniciais | SQLite até `SecureAccountSessions` | Resultado com `EnforceDataIntegrity` |
| --- | --- | --- | --- |
| `Cards.CardId` | Obrigatório e sem default SQL | `INTEGER NOT NULL DEFAULT 0` | `INTEGER NOT NULL` sem default nas três fontes. Zeros existentes são copiados e ficam fora do índice parcial |
| `Users.CredentialVersion` e `RequiresPasswordReset` | Obrigatórios e sem default SQL | `DEFAULT '00000000-0000-0000-0000-000000000000'` e `DEFAULT 0` | Defaults de backfill removidos. Os valores registrados são copiados integralmente e novas gravações fornecem os campos |
| `MatchPlayers.Seat` e FK de usuário | Ausentes | Ausentes | Assento, FK e índices compostos em todas as fontes |
| PKs, tipos, demais FKs, índices e constraints | Entidades e modelo do snapshot | Inspecionados por `sqlite_schema` e PRAGMAs | As definições físicas de todas as tabelas e índices autorais migrados coincidem com as materializadas a partir de `GenerateCreateScript`. As tabelas operacionais do EF pertencem só à execução de migrations |

`HasPendingModelChanges()` compara modelo e snapshot. A comparação física foi feita separadamente. Materializar `GenerateCreateScript()` foi restrito a um SQLite de referência em memória para inspeção. O provisionamento do produto e os testes de atualização aplicaram migrations.

## 7. Constraints e índices anteriores e novos

| Área | Mantidos | Adicionados ou substituídos |
| --- | --- | --- |
| Identidade | PKs, `IX_Users_Nickname`, `IX_UserSessions_UserId`, `IX_UserSessions_ExpiresAtUtc` | `CK_Users_Id`, `CK_Users_Nickname`, `CK_Users_Credential`, `CK_UserSessions_Id`, `CK_UserSessions_CredentialVersion`, `CK_UserSessions_Dates` |
| Catálogo e deck | PKs, `IX_Decks_UserId`, `IX_DeckCards_CardId` | `IX_Cards_CardId` parcial único e checks de ID e tipo. `IX_DeckCards_DeckId_CardId` único substitui o índice simples `IX_DeckCards_DeckId`. `CK_DeckCards_Count` |
| Sala | PKs | Código único e check de formato. `IX_MatchPlayers_MatchId_Seat`, `IX_MatchPlayers_MatchId_UserId` substituem o índice simples `IX_MatchPlayers_MatchId`. `IX_MatchPlayers_UserId` apoia a FK e `CK_MatchPlayers_Seat` restringe os assentos |

Os compostos começam pelos mesmos campos usados nas buscas e cascatas anteriores. A comparação de nickname permanece exata e sensível a maiúsculas/minúsculas. A propriedade do deck continua usando o GUID do dono e o GUID do deck, com o índice de dono para listagem e a PK para localizar um deck específico.

## 8. Estratégia de integridade das partidas e participantes

O host cria sala e assento 1 na mesma transação. Um código colidido é tratado pelo índice único e `ON CONFLICT (Code) DO NOTHING`, seguido por nova geração. A entrada usa um `INSERT … SELECT` condicionado à existência do usuário e de um único membro diferente. O assento gravado é o complementar `3 - Seat`. Os índices únicos e o `CHECK` cobrem inserções concorrentes e gravações diretas. Nova entrada da mesma conta continua idempotente.

`MatchSeats.FindAsync` lê a sala por código com o vínculo do ator e devolve assentos persistidos em ordem. `DuelState` conserva o número vindo do banco, inclusive se o convidado abrir a conexão primeiro. Uma tentativa de criar sala com conta sem registro falha sem deixar a sala órfã. O lobby responde com mensagem genérica e conserva a autenticação e o antiforgery.

## 9. Alterações em decks, catálogo, usuários e sessões

- **Decks.** Contextos criados por operação evitam ler estado rastreado por uma operação anterior. Adição e remoção serializam leitura, regra e escrita. O limite de 3 decks, 50 cartas e 3 cópias continua sendo a política existente da aplicação. A proteção física de composição garante apenas unicidade e contagem inteira positiva dentro de `Int32`. Nenhum limite novo de gameplay foi criado.
- **Catálogo.** `CardService.ImportAsync` exige ID externo positivo no lote e usa a restrição parcial como alvo do UPSERT. A primeira ocorrência persistida vence, as duplicatas posteriores são contabilizadas como ignoradas e nenhum registro existente é sobrescrito. Qualquer outra falha no lote reverte as inserções anteriores. A política `CatalogOperator` é revalidada antes da gravação.
- **Usuários.** `Id` e a versão seguem o GUID canônico que o provedor grava. A política do aplicativo para nickname, hashing e recuperação é preservada. A versão zero continua admissível na conta bloqueada para recuperação por migração histórica. A validação de hash permanece com o autenticador.
- **Sessões.** `ExpiresAtUtc` é obrigatório e `RevokedAtUtc` aceita `NULL`. O banco aceita a representação usada pelo EF, `yyyy-MM-dd HH:mm:ss` com até sete casas decimais opcionais. Essa forma mantém as comparações cronológicas por texto. Duração e critérios de expiração/revogação continuam no código. A conexão configurada por `AddDbContextFactory` força a ativação de FKs, incluindo o caminho da recuperação.

## 10. Transações revisadas

| Operação | Limite atômico e tratamento |
| --- | --- |
| Registro de conta | Um `INSERT` parametrizado. Conflito de nickname continua idempotente com `ON CONFLICT` |
| Login, rehash e sessões | Verifica a senha antes de obter a trava de escrita. Revalida a versão e o reset pendente sob a transação. Limpeza de sessões expiradas, eventual rehash e nova sessão entram no mesmo commit |
| Recuperar conta e revogar | Troca de hash, versão e flag em um `SaveChanges` com token de concorrência. Logout faz `UPDATE` condicional da sessão específica |
| Criar sala | Código e assento do host no mesmo commit. Erro de FK desfaz as duas gravações |
| Entrar na sala | Um statement de escrita verifica capacidade e insere. Leitura posterior confirma a entrada idempotente |
| Criar deck, aumentar ou reduzir cópia | Transação de escrita cobre leitura e mutação em cada operação. Renomear usa um `UPDATE` filtrado pelo dono |
| Importar catálogo | Um commit para o lote. Conflitos de ID externo seguem a política de ignorar. Outras violações revertem o lote |

## 11. Migrations criadas

`20261218062843_EnforceDataIntegrity` é a única migration nova. O designer e o snapshot registram o modelo final. `Up` arquiva as sete tabelas de domínio em tabelas temporárias da mesma conexão, remove primeiro as dependentes, recria primeiro as principais e copia os dados com as novas constraints. Índices e verificação de FKs entram na mesma transação da migration. As FKs podem continuar ligadas durante a reconstrução. Esse ordenamento evita cascatas durante a substituição. `Down` repõe o schema físico anterior, inclusive os defaults históricos, e retira a coluna nova de assento. Os testes cobrem upgrade, downgrade e novo upgrade com dados. [Reconstrução de tabelas no SQLite](https://sqlite.org/lang_altertable.html) · [Limitações de migrations do provedor EF Core](https://learn.microsoft.com/en-us/ef/core/providers/sqlite/limitations).

## 12. Estratégia para bancos legados inconsistentes

Antes de atualizar um ambiente, use uma cópia isolada e consistente da base, com as aplicações desconectadas durante a alteração. Uma violação pode ser localizada, sem mostrar dados de usuários, pelas seguintes verificações na cópia:

```sql
PRAGMA integrity_check;
PRAGMA foreign_key_check;
SELECT count(*) FROM (SELECT Code FROM Matches GROUP BY Code HAVING count(*) > 1);
SELECT count(*) FROM (SELECT MatchId FROM MatchPlayers GROUP BY MatchId HAVING count(*) > 2);
SELECT count(*) FROM (SELECT MatchId, UserId FROM MatchPlayers GROUP BY MatchId, UserId HAVING count(*) > 1);
SELECT count(*) FROM MatchPlayers p LEFT JOIN Users u ON u.Id = p.UserId WHERE u.Id IS NULL;
SELECT count(*) FROM (SELECT CardId FROM Cards WHERE CardId > 0 GROUP BY CardId HAVING count(*) > 1);
SELECT count(*) FROM (SELECT DeckId, CardId FROM DeckCards GROUP BY DeckId, CardId HAVING count(*) > 1);
SELECT count(*) FROM DeckCards WHERE typeof(Count) <> 'integer' OR Count NOT BETWEEN 1 AND 2147483647;
```

A tentativa de atualização na cópia aplica também `NOT NULL`, os checks de formato e demais FKs. Uma falha identifica a constraint ou as colunas envolvidas e a transação restaura tabelas, dados, índices e versão anteriores. A migration interrompe a operação diante de dependências externas por FK ou índices/triggers sobre as tabelas reconstruídas que o projeto não conhece. Se a origem tiver problemas, o responsável pelos dados deve identificar os vínculos corretos antes de repetir a atualização. A tarefa não escolhe titular, participante ou carta a descartar. Para salas válidas antigas, `ROW_NUMBER` pelo `rowid` existente na sala atribui rótulos de assento aos membros que já existem. Essa ordem serve para rotular, sem inferir identidade de host em dados históricos.

## 13. Evidências de preservação dos dados

- Atualização a partir de `AddMatches` preserva IDs e referências da composição e da sala. A migração histórica de contas continua marcando a conta legada para reset conforme a política da Tarefa 02.
- Atualização a partir de `SecureAccountSessions` compara o conteúdo das sete tabelas antes e depois. Duas cartas antigas que compartilham zero, os vínculos de proprietários e participantes e uma sessão sintética foram preservados. A volta à versão anterior e a reaplicação preservaram o mesmo conjunto.
- Cada cenário incompatível compara as linhas, a versão registrada e a ausência de `Seat` depois da falha. Os casos cobrem código e composição duplicados, assento acima da capacidade, membro repetido, órfãos, nulo em código, quantidade negativa, ID externo duplicado ou negativo e data inválida.
- SHA-256 de `game.db`, `game.db-wal` e `game.db-shm` conferidos antes e depois. Os três arquivos originais permaneceram iguais. Nenhum backup original foi localizado na árvore do projeto. As evidências do SQLite usam bases sintéticas. Nenhum registro ou hash original integra este relatório.

## 14. Arquivos criados e alterados

| Caminho | Finalidade |
| --- | --- |
| `YuGiOh-Unrestricted.Core/Models/MatchPlayer.cs` e `YuGiOh-Unrestricted.Core/Services/DeckRules.cs` | Assento e navegação do usuário. Soma de quantidades em `long` na validação de adição para lidar com composições legadas fora do limite de produto |
| `YuGiOh-Unrestricted.Infrastructure/Data/GameDbContext.cs` e `Migrations/` | Modelo físico, migration nova com designer e snapshot atualizado |
| `YuGiOh-Unrestricted.Infrastructure/Security/MatchSeats.cs` | Reserva e leitura por assento persistido |
| `YuGiOh-Unrestricted.Hubs/Runtime/DuelState.cs` | Usa o assento recebido da persistência |
| `YuGiOh-Unrestricted.Infrastructure/Services/Implementations/` e `Services/Interfaces/` | Escritas transacionais em deck e importação idempotente de catálogo |
| `YuGiOh-Unrestricted/Program.cs`, `Controllers/LobbyController.cs`, `Security/AccountService.cs`, `Pages/ImportCards.razor` | FKs por conexão, tratamento dos conflitos de sala e deck, transação de login e integração do importador |
| `YuGiOh-Unrestricted.Tests/Persistence/` e `Integration/` | Testes de schema, rollback, concorrência e adaptações de contratos afetados |

## 15. Testes anteriores e novos

Os 62 casos anteriores foram preservados. `MigrationTests` passou a esperar a sexta migration, usar códigos no formato do lobby e fornecer o novo assento explícito. O teste de exclusões passou a verificar `RESTRICT` em cartas compartilhadas e usuários participantes, além das cascatas mantidas. `CardServiceTests` e `DeckServiceTests` passaram a usar a fábrica de contextos. O teste do quarto deck passou a esperar a exceção específica do limite, com a mesma regra funcional.

Os 19 casos adicionais verificam schema físico versus modelo, upgrade e downgrade com dados, doze ocorrências de incompatibilidade legada, rejeições por SQL direto, rollback de importação e de criação de sala e escritas concorrentes de deck. O teste anterior de entrada concorrente na sala continua verificando que só um convidado conquista o último assento e que a reentrada é idempotente. As fixtures usam SQLite relacional em memória ou arquivos temporários.

## 16. Resultados de compilação

| Comando | Resultado |
| --- | --- |
| `dotnet restore YuGiOh-Unrestricted.sln -p:NuGetAuditMode=all` | Saída zero |
| `dotnet build YuGiOh-Unrestricted.sln -c Debug --no-restore` | Zero avisos e zero erros |
| `dotnet build YuGiOh-Unrestricted.sln -c Release --no-restore` | Zero avisos e zero erros |
| `dotnet test --solution YuGiOh-Unrestricted.sln -c Debug --no-build --no-restore` | 81 aprovados, zero falhas e zero ignorados |
| `dotnet test --solution YuGiOh-Unrestricted.sln -c Release --no-build --no-restore` | 81 aprovados, zero falhas e zero ignorados |
| `dotnet ef migrations has-pending-model-changes` com os projetos Infrastructure e Web | Modelo sem mudanças pendentes |

O provisionamento do zero ainda emite o aviso operacional histórico de `AddMatchPlayers` sobre `PRAGMA foreign_keys` fora de uma transação. O arquivo histórico e o aviso foram preservados. A nova migration executou a reconstrução em transação e a atualização a partir da versão anterior terminou sem esse aviso.

## 17. Auditoria de dependências

`dotnet list YuGiOh-Unrestricted.sln package --vulnerable --include-transitive --format json --no-restore` incluiu os cinco projetos. Nenhum pacote direto ou transitivo vulnerável foi reportado pelo NuGet nessa execução. Manifests de dependências e versões foram preservados.

## 18. Resultados das verificações SQLite

- `PRAGMA integrity_check` retornou `ok` nas instalações sintéticas inspecionadas. `PRAGMA foreign_key_check` não retornou violações em bases migradas com dados válidos. A fixture de órfão confirma a detecção deliberada e o rollback.
- `PRAGMA foreign_keys` retornou `1` nas conexões dos testes. O host aplica `Foreign Keys=True` na fábrica, após resolução da configuração do ambiente. A comparação física examinou `sqlite_schema` e `pragma_table_info`, incluiu defaults, FKs, índices, nulabilidade e checks e coincidiu com o script do EF.
- O CLI executou todas as migrations em um SQLite vazio e atualizou separadamente uma base sintética da versão anterior. A suíte realizou também a atualização desde a versão anterior ao ajuste do nome `MatchPlayers`. [PRAGMAs do SQLite](https://www.sqlite.org/pragma.html).

## 19. Resultados da validação no navegador

Microsoft Edge com três contextos de navegação separados para operador/host, convidado e terceiro usuário, além de um contexto de viewport móvel. O host subiu em loopback, com o endereço interno do GameHub configurado para o mesmo host, e usou SQLite sintético criado com todas as migrations. Uma primeira rodada em porta alternativa ficou sem acesso ao hub porque a origem interna ainda apontava para a porta padrão. A rodada completa repetida com a origem explicitamente configurada aprovou os 12 cenários.

| Cenário | Resultado observado |
| --- | --- |
| Cadastro e login | Operador e jogadores sintéticos autenticados. Login também renderizou no viewport móvel |
| Importação autorizada | Arquivo sintético com o mesmo ID duas vezes criou uma carta e ignorou uma entrada. Reimportar ignorou as duas. Conta comum recebeu acesso indisponível |
| Criação e edição de decks | Dois decks criados, busca, detalhe, adição e remoção verificadas. Nome alterado persistiu após nova navegação |
| Sala e assentos | Host criou, convidado ocupou a segunda vaga, terceiro autenticado recebeu status 409 na tentativa pelo lobby e acesso indisponível ao navegar diretamente |
| Preparação e início | Cada jogador selecionou seu deck, marcou `Ready` e abriu a mesa |
| Ações sincronizadas | Compra, embaralhamento, movimentação, alteração de vida própria, dado e moeda apareceram na partida |
| Permissões e visualizações | Pedido aprovado, recusado e cancelado. Checkbox alterado durante o duelo. Visualização de mão e seleção do deck encerradas por ambos em momentos separados |
| Log e reentrada | Texto do log comparado entre os participantes, sem nome da carta privada, e recuperado ao reabrir a partida. Encerramento apareceu para ambos |
| Logout | Botão de logout retirou a sessão e a URL do duelo deixou de exibir a mesa nesse contexto |

O console registrou a resposta 409 esperada e a falta de `/favicon.ico`. Nenhuma exceção JavaScript foi registrada na rodada final.

## 20. Matriz de resolução da auditoria original

| Item | Estado | Evidência |
| --- | --- | --- |
| I06 · Arquivos SQLite versionados | PARCIALMENTE RESOLVIDO | Arquivos originais ignorados e íntegros. Histórico Git preservado conforme exigido |
| I14 · Duplicatas de ID externo | RESOLVIDO | Índice parcial, UPSERT e testes de repetição. Zero continua representando ausência de identificador externo |
| I15 · Custo do importador | PARCIALMENTE RESOLVIDO | Removeu a consulta prévia por carta. O arquivo ainda é materializado no limite existente de 10 MB e cada item tem um statement. Otimização ampla fica fora do escopo |
| I16 · Integridade relacional do lobby | RESOLVIDO | Código único, associação obrigatória com usuário e partida, unicidade de assento e participante, limite físico de dois e criação com rollback |
| I17 · Concorrência nos limites do deck | RESOLVIDO | Leituras e escritas dependentes serializadas e composição única no banco. As capacidades de produto continuam no serviço |
| I24 · Ausência de suíte automatizada | PARCIALMENTE RESOLVIDO | 81 testes aprovados. A cobertura de consistência SQLite aumentou, e testes de carga e múltiplas instâncias ficam fora desta etapa |
| I29 · Contexto EF com a vida do circuito | PARCIALMENTE RESOLVIDO | Consultas de cards e decks e o importador usam contextos por operação. A infraestrutura de DI restante foi preservada |
| I35 · Default externo diferente do modelo | RESOLVIDO | Default SQL de `Cards.CardId` removido com preservação dos valores e comparação física com o modelo |

## 21. Problemas pendentes e limitações

- Bases legadas com associações sem titular, duplicatas ou outros valores ambíguos exigem decisão explícita do responsável pelos dados. A migration detecta e reverte a tentativa. A Tarefa 04 não inspecionou dados dos bancos originais, portanto seu conteúdo não foi classificado como compatível ou incompatível com a nova migration.
- A reconstrução copia as tabelas de domínio no SQLite e requer espaço temporário. O volume de produção, o tempo de indisponibilidade e a carga simultânea não foram medidos. Extensões manuais dependentes requerem revisão antes da atualização.
- Validade do hash, política completa de nickname e regras de sessão dependentes do relógio ou da versão atual continuam na aplicação. Limites de tamanho e composição de deck continuam sendo decisões de produto. A expansão de composições diretamente inseridas fora desses limites para o tabuleiro não foi exercitada.
- Tabuleiro e histórico de duelo continuam em memória. Recuperação após reinício, descarte de partidas e coordenação entre instâncias pertencem às tarefas posteriores.

## 22. Critérios de aceitação individualizados

| Critério | Estado | Evidência |
| --- | --- | --- |
| Estabelecer o baseline real antes da implementação | ATENDIDO | 62 testes em Debug antes das alterações, branch e índice registrados |
| Inventariar as tabelas e comparar modelo, snapshot e schema físico | ATENDIDO | Seções 4 a 7 e teste de igualdade das definições SQLite |
| Investigar e corrigir o default de `Cards.CardId` | ATENDIDO | Comparação antes/depois em `pragma_table_info`, preservação dos zeros explícitos e igualdade do schema final |
| Bloquear órfãos e revisar exclusões de todas as FKs | ATENDIDO | FKs ligadas, testes diretos para usuário e partida de participantes, deck e carta da composição e usuário de sessão, cascata e restrição exercitadas |
| Garantir código único com formato compatível com o lobby | ATENDIDO | Índice e `CHECK`, duplicata e minúsculas rejeitadas por SQL direto |
| Garantir participantes distintos e dois assentos únicos | ATENDIDO | Dois índices compostos e domínio 1/2, com testes de duplicata, assento ocupado e terceira entrada |
| Preservar a entrada concorrente e reentrada idempotente | ATENDIDO | Teste de dois convidados disputando o último lugar e reentrada do host/convidado |
| Proteger composição, quantidades e identificadores do catálogo | ATENDIDO | Testes diretos de duplicata, FK, zero, negativo, fracionário e ID externo. Reimportação no Edge |
| Preservar as regras existentes de deck em operações concorrentes | ATENDIDO | Criação, adição e remoção disputadas por múltiplas conexões e validação dos limites existentes nos testes anteriores |
| Proteger usuários e sessões sem mudar a autenticação | ATENDIDO | Chaves, checks de versão e datas, unicidade binária, suíte de autenticação e logout no Edge |
| Verificar atomicidade e rollback | ATENDIDO | Falha após inserção de sala e falha intermediária em importação removem todas as alterações da operação. Login inclui a limpeza e a criação num commit |
| Criar schema desde o início e atualizar versões anteriores | ATENDIDO | Cinco migrations históricas mais a nova, upgrade com dados a partir de `AddMatches` e `SecureAccountSessions`, downgrade e reaplicação |
| Abortar com segurança ao identificar legados incompatíveis | ATENDIDO | Doze cenários de dados legados preservam schema, linhas e histórico anteriores após erro |
| Verificar `integrity_check`, `foreign_key_check` e FKs por conexão | ATENDIDO | Quatro bases temporárias inspecionadas por PRAGMA. A suíte compara estrutura e consulta `foreign_keys` |
| Validar fluxo funcional em contextos separados no navegador | ATENDIDO | Doze cenários aprovados no Edge em SQLite migrado |
| Executar restore, builds, testes, auditoria NuGet e verificação de migrations pendentes | ATENDIDO | Seções 16 e 17 |
| Preservar arquivos originais, migrations históricas, branch e índice | ATENDIDO | Comparação de hashes e Git, sem `commit` ou `push` |
| Medir tempo de rebuild em volume de produção ou desempenho distribuído | NÃO VERIFICADO | Cenários fora do escopo da integridade relacional local |

## 23. Estado final do Git

`Codex`, HEAD `74289e6`, sem divergência de `origin/Codex`. O conteúdo do índice é igual à listagem inicial. Alterações permanecem no working tree e os arquivos novos estão não rastreados. Nenhum commit, push ou troca de branch foi realizado. `git diff --check` passou. Migrations históricas e dependências foram preservadas. A comparação repetida de SHA-256 confirmou os três arquivos originais intactos.

## 24. Conclusão

- **Revisão estrutural e relacional.** Modelo, snapshot e SQLite foram comparados depois da reconstrução. A revisão ajustou os checks de datas para a representação comparada pelo EF e de GUIDs para a representação canônica emitida pelo provedor. Os testes diretos foram repetidos em Debug e Release.
- **Revisão de migrations e transações.** O ensaio de cópia e downgrade preservou IDs e relacionamentos válidos. Casos incompatíveis falharam sem gravação parcial. Os testes de rollback e concorrência exercitaram conexões reais com o SQLite.
- **Revisão de regressões e escopo.** A primeira rodada depois de alterar a configuração do provedor mostrou que a leitura antecipada da conexão ignorava a configuração tardia da fábrica de testes e criava uma base sintética no diretório de build. A resolução voltou para a criação das opções via DI, a base gerada foi isolada e toda a suíte foi repetida. Os checks por hash confirmaram a integridade dos originais. A rodada de navegador com a origem local do hub corrigida passou nos 12 cenários.

Os critérios obrigatórios foram verificados. O total passou de 62 para 81 testes aprovados em cada configuração. As anomalias de dados legados ficam sujeitas à validação e à identificação da origem de cada vínculo antes da atualização de um ambiente existente.
