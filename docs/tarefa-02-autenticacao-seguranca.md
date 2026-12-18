# Tarefa 02 · Autenticação, segurança e sessões

## 1. Resumo executivo

O YuGiOh-Unrestricted passou a usar autenticação por cookie do ASP.NET Core, credenciais com hash versionado e sessões revogáveis no SQLite. Cadastro e login são operações separadas. A migration nova invalida as credenciais legadas e preserva as identidades e os decks. O lobby grava a identidade reconstruída da sessão tanto na criação quanto na entrada de outro jogador. Blazor Server e o cliente SignalR .NET continuam hospedados no servidor. Os fluxos continuam acessíveis diretamente pelo navegador.

O ponto de partida foi a branch `Codex`, commit `2510f5b49047e14df45fe228fd3a566aa48ada62`, alinhada a `origin/Codex`, com working tree e índice limpos. A Tarefa 01 já estava commitada. A suíte de referência passou com 28 casos antes das alterações. O SDK oficial .NET 10.0.405 isolado da Tarefa 01 foi reutilizado. Os binários executaram com .NET e ASP.NET Core 10.0.16. Nenhum SDK foi instalado globalmente.

## 2. Arquitetura anterior e atual

| Ponto | Antes | Agora |
| --- | --- | --- |
| Login e cadastro | `Program.cs` criava a conta no primeiro login, guardava o valor recebido em `User.PasswordHash` e o comparava diretamente | `AccountEndpoints` encaminha ao `AccountService`. Cadastro e login são independentes. A verificação usa `PasswordHasher<User>` |
| Identificação HTTP | `/auth/me` interpretava os cookies `uid` e `nick`. Forms também transmitiam IDs de autor | Ticket protegido de cookie, claims de usuário/sessão, validação da sessão SQLite por requisição e reconstrução do nickname a partir da conta |
| Identificação Blazor | `App.razor` lia cookies por HttpContext e alimentava `AppState` scoped. Esse objeto não era o mesmo do MVC e não mantinha estado confiável | `AuthenticationStateProvider` e `CascadingAuthenticationState` carregam o principal inicial e revalidam o circuito sem depender de HttpContext interativo. `AppState` foi removido |
| Lobby | `LobbyController` recebia um AppState de novo escopo e podia persistir nick vazio e GUID vazio | O controller usa o principal da requisição, consulta a sessão e usa o GUID e nickname canônicos |
| Decks e duelo | Os POSTs estavam abertos. `/decks/create` gravava em GET. Alguns comandos precisavam do campo `userId` | Grupo de endpoints autenticado e com antiforgery. Criação exige POST. Ações com autor explícito usam claim de GUID. IDs para deck, carta e destino continuam entradas do domínio |
| GameHub | Conexão adicional server-side anônima. `JoinBattle` recebia nickname e GUID de identidade fornecidos pelo cliente | Política Bearer do ASP.NET Core, ticket de finalidade `GameConnection` e sessão validada. `JoinBattle` recebe só o código da sala. O hub identifica o jogador no servidor |

Requests HTTP e negociações do hub têm escopos próprios. A conexão do circuito Blazor dura além do request que prerenderiza a página. Battle abre uma **segunda conexão**, como cliente .NET no servidor, que não recebe o cookie do navegador. O singleton MatchRuntime troca estado de jogo, não tem autoridade de sessão. `SessionStore` e `AccountService` abrem contextos curtos pelo `IDbContextFactory`; serviços existentes mantêm a resolução scoped de `GameDbContext`.

## 3. Cadastro e login

```mermaid
sequenceDiagram
  participant N as Navegador
  participant H as Endpoints HTTP
  participant A as AccountService
  participant S as SQLite
  N->>H: GET /login e token do formulário
  N->>H: POST /auth/register com token
  H->>H: Rate limit e antiforgery
  H->>A: Validar entrada e registrar
  A->>A: Gerar hash oficial com salt
  A->>S: Inserir sob a restrição de unicidade
  H-->>N: Resultado genérico para cadastro válido ou nome existente
  N->>H: POST /auth/login com token
  H->>A: Autenticar sem criar conta
  A->>S: Ler usuário e, em caso válido, gravar sessão
  H-->>N: Cookie protegido e redirect a /lobby ou erro genérico
```

Nickname novo admite 3–32 unidades UTF-16, sem controles ou espaços nas bordas. O sistema mantém a comparação e a unicidade exata do SQLite legado. Senha admite 15–128 caracteres Unicode, incluindo espaços, sem edição, truncamento ou regra artificial de composição. Os dados de formulário têm limites independentes. HTML mostra feedback de forma genérica para credencial inválida, inexistente ou legada. Cadastro duplicado recebe a mesma indicação que cadastro bem formado. O `INSERT … ON CONFLICT (Nickname) DO NOTHING` parametrizado usa o índice único para resolver tentativas simultâneas.

## 4. Ciclo de vida da sessão

```mermaid
stateDiagram-v2
  [*] --> SemSessao
  SemSessao --> Ativa: Login verificado e sessão persistida
  Ativa --> Ativa: Validar sessão e versão da credencial
  Ativa --> Revogada: POST logout ou novo login na mesma sessão
  Ativa --> Invalidada: Redefinição troca a versão da credencial
  Ativa --> Expirada: Chega ao prazo absoluto
  Revogada --> SemSessao: Rejeitar ticket
  Invalidada --> SemSessao: Rejeitar ticket
  Expirada --> SemSessao: Rejeitar ticket
  SemSessao --> Ativa: Outro login válido
```

## 5. HTTP, Blazor e SignalR

```mermaid
sequenceDiagram
  participant N as Navegador
  participant H as HTTP e cookie
  participant B as Circuito Blazor e Battle
  participant G as GameHub
  participant S as SessionStore
  N->>H: Requisição com ticket protegido
  H->>S: Validar usuário, sessão e versão
  H-->>B: Claims autenticadas no circuito
  B->>S: Revalidar antes de trocar credencial
  B->>G: Bearer curto pelo cliente .NET do servidor
  G->>S: Verificar sessão na conexão e nos comandos
  G-->>B: Snapshot após validar sessão do destinatário
  B-->>N: Renderização no circuito
  N->>H: Logout POST
  H->>S: Revogar sessão correspondente
  G->>S: Barrar nova emissão para sessão inválida
  B->>S: Revalidar circuito e retirar acesso
```

## 6. Hashing e contenção de tentativas

Foi escolhido o `PasswordHasher<User>` V3 do ASP.NET Core Identity, sem adicionar o sistema completo de Identity. A implementação oficial gera salt individual aleatório e registra versão, PRF e iterações em seu formato. A opção foi configurada para PBKDF2-HMAC-SHA512 com 600.000 iterações, acima do patamar SHA512 publicado pela OWASP consultada. Apenas um verificador oficial que autentica com `SuccessRehashNeeded` pode ser atualizado no login. Valores legados e hashes malformados falham sem fallback. O nickname não prova identidade. A saída pública `/auth/me` contém GUID e nickname, e `PasswordHash` está marcado para exclusão de serialização JSON. [Implementação oficial PasswordHasher](https://github.com/dotnet/aspnetcore/blob/v10.0.0/src/Identity/Extensions.Core/src/PasswordHasher.cs), [OWASP Password Storage](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html).

`AuthenticationSetup` limita cadastro e login conjuntamente por origem observada no servidor. São 10 tentativas por minuto por bucket e até 4 pedidos de conta concorrentes no processo, sem fila. O mapeamento da origem para até 1.024 buckets limita a quantidade de partições e admite colisões. `Authentication__AttemptsPerOrigin` permite ajuste testável. O login verifica um hash substituto para usuário ausente ou em recuperação, e o endpoint retorna erro genérico nesses casos. Não há bloqueio automático por conta, e o proxy deve ser configurado separadamente para encaminhar IP e HTTPS apenas de intermediários confiáveis. Limite por origem é contenção, não proteção completa contra origens distribuídas. [Rate limiting do ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/performance/rate-limit?view=aspnetcore-10.0).

## 7. Recuperação de contas legadas

A migration `20261218032953_SecureAccountSessions` marca todas as contas existentes como `RequiresPasswordReset` e esvazia o valor antigo. Não tenta interpretar o formato antigo mesmo quando uma string coincidir com um hash válido. A recuperação é uma operação local de operador, após comprovar a titularidade por canal confiável independente do nickname. Se a titularidade não puder ser comprovada, a conta deve permanecer bloqueada. Não há endpoint público de recuperação, credencial administrativa fixa ou requisito de e-mail.

Para uso futuro sobre uma base **já migrada e explicitamente escolhida**, o operador executa em terminal interativo, a partir da solução:

```powershell
dotnet run --project YuGiOh-Unrestricted --no-launch-profile -- recover-account <GUID-verificado> <caminho-absoluto-do-SQLite-migrado>
```

O comando exige SQLite existente, abre-o em modo de leitura/escrita sem criação e não executa migrations. O terminal pede e confirma a nova senha com entrada oculta. A identificação do usuário, o provisionamento do banco e a autoridade local sobre o arquivo são responsabilidades do operador. Use uma nova senha escolhida pelo titular em canal privado e evite transmiti-la em argumentos, arquivo ou logs. O reset preserva GUID/nickname, substitui o verificador e rotaciona a versão de credencial. Cookies antigos e tickets do GameHub vinculados à versão anterior deixam de ser aceitos. Os testes usaram a mesma lógica de reset sobre contas sintéticas. O modo interativo do CLI não foi usado sobre contas reais.

## 8. Modelo e política de sessões

- `User.RequiresPasswordReset` impede uso dos registros migrados até a redefinição. `User.CredentialVersion` é um GUID de versão e token de concorrência. Sua troca invalida todas as sessões antigas da conta, inclusive um login que leu o verificador antes da redefinição e gravou a sessão depois.
- `UserSession` mantém ID aleatório, FK ao usuário, versão observada, expiração UTC absoluta e instante de revogação. Não registra senha, IP, navegador ou dados pessoais adicionais. O índice em expiração atende limpeza oportunista de registros expirados a cada login bem-sucedido. A cascata na FK remove sessões de um usuário removido.
- A duração é de oito horas por padrão, configurável com `Authentication__LifetimeMinutes` entre 1 e 1.440. Não há sliding expiration ou renovação indefinida. Logins em clientes independentes recebem sessões distintas. Um novo login com uma sessão existente revoga a sessão usada naquele navegador; logout revoga a sessão corrente e afeta todas as abas que compartilham seu cookie. Outras sessões ficam ativas, exceto na redefinição de senha.
- Requisições e comandos consultam a sessão no servidor. O circuito revalida a cada 15 segundos por padrão (`Authentication__RevalidationSeconds`, 1–60), e páginas de leitura e ações sensíveis validam novamente ao executar. O layout pode refletir o estado anterior brevemente em outra aba até a revalidação, sem autorizar uma nova operação protegida nesse intervalo.
- Não foi criado estado de desativação de conta ou interface de troca de senha. A redefinição operada localmente fornece a rotação e a invalidação exigidas nesta etapa.

## 9. Cookies, Data Protection e transporte

`ygo.session` é o cookie HttpOnly, `SameSite=Lax`, path `/`, sem Domain ampliado, com política `Secure=Always` fora de Development e `SameAsRequest` em Development. O ticket é protegido pelo Cookie Authentication e Data Protection. Contém as claims de GUID de usuário, identificador da sessão e nome de exibição, sem segredo, hash ou prova de identidade baseada no nome. O servidor relê o ID e o nickname da base em vez de confiar na apresentação. Não há cookie de login persistente por padrão. O prazo do ticket e a sessão têm expiração absoluta. `uid` e `nick` são ignorados e removidos no login/logout.

Para futura implantação, mantenha o key ring fora do repositório e do web root, com acesso restrito ao processo, armazenamento durável, proteção em repouso, backups controlados e isolamento entre ambientes. Não compartilhe chaves de teste e produção. A implantação atrás de proxy deve preservar HTTPS via configuração restrita aos proxies conhecidos. A operação distribuída de sessão não faz parte desta tarefa. [Cookie Authentication](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/cookie?view=aspnetcore-10.0), [Data Protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/introduction?view=aspnetcore-10.0).

## 10. Proteções HTTP

`Program.cs` posiciona redirecionamento HTTPS e HSTS fora de Development. O pipeline usa routing, autenticação, rate limiter, autorização e antiforgery nessa ordem, antes dos endpoints. O setup usa `Authentication__HttpsPort` (443 por padrão) para redirecionamento. O perfil HTTP local conserva Development. O test host usa URLs HTTPS e verificou os atributos Secure/HttpOnly/SameSite.

`_Host.cshtml` emite o token de formulário pelo antiforgery oficial no request que prerenderiza App. `FormToken` o propaga aos POSTs HTML. `FormProtection` chama a validação em Minimal APIs e responde 400 quando a proteção falha. Os forms mutáveis de `LobbyController` têm `[ValidateAntiForgeryToken]`. A importação usa InputFile/EditForm dentro do circuito autenticado, com checagem ativa de sessão no servidor antes da leitura e antes de persistir. O antiforgery do formulário não substitui a autenticação. O limite de corpo para forms Minimal API é 16 KiB, com máximo de 32 valores e 4.096 caracteres por valor no parser compartilhado.

Criação de deck migrou de efeito colateral em GET para `POST /decks/create`. `GET /decks/create` só renderiza o formulário. Move usa validação oficial de URL local e não redireciona quando um `returnTo` externo é recebido. Logout exige identidade e antiforgery e revoga o registro antes de limpar o cookie. Os endpoints protegidos usam 401 para falta de autenticação e 403 para negativa de política após autenticação. As rotas Blazor mostram a instrução de login sem renderizar o componente protegido. [Antiforgery oficial](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0).

## 11. Classificação de endpoints

| Caminho | Acesso e proteção atual | Autorização futura |
| --- | --- | --- |
| `GET /`, `GET /login` e ativos estáticos | Público | — |
| `POST /auth/register`, `POST /auth/login` | Público, antiforgery e rate limiting | — |
| `GET /auth/me`, `POST /auth/logout` | Cookie com sessão ativa. Logout exige antiforgery | — |
| `/_blazor` | Infraestrutura pública para servir circuitos inclusive de login. Páginas protegidas e operações verificam sessão | — |
| `GET /decks`, `GET /decks/create`, `POST /decks/create` | Página autenticada e POST com antiforgery, criação usa GUID da claim | Controle por recurso para outras operações |
| `GET /deckbuilder/{DeckId}`, `POST /deckbuilder/{deckId}/{add,remove,rename}` | Página autenticada com revalidação. POST com cookie ativo e antiforgery | Verificar titularidade de cada deck e operação |
| `GET /lobby`, `POST /lobby/{create,join}` | Sessão ativa. POST rejeita falta de antiforgery e persiste identidade canônica | Vagas e concorrência |
| `GET /battle`, `GET /battle/{Code}`, `POST /battle/{code}/{select-deck,ready,draw,reveal,facedown,defense,move,shuffle,lp,coin-shared,dice-shared}` | Circuito autenticado, cookie ativo e antiforgery nos POSTs. Autor dos comandos que o recebem é obtido das claims. `targetUserId` ainda identifica destino do jogo | Participação, propriedade e permissões dos comandos |
| `/gamehub` e negociação | Só Bearer `GameConnection`, revalidado contra SQLite. O cookie não é encaminhado do navegador | Participação e projeção privada dos snapshots |
| `GET /import-cards` e callbacks do circuito | Página autenticada e verificação server-side da sessão antes de escrever | Função de operador e política de catálogo |

## 12. Lobby

`LobbyController.Create` e `Join` usam `SessionStore.ValidateAsync(User, ...)`, recusam sessão inválida e identidade sem nickname, e gravam `MatchPlayer.UserId` e `Nickname` devolvidos pela consulta da conta. Nenhum campo de autor enviado pelo formulário é lido. Em testes e no navegador foram criados dois usuários sintéticos distintos e a associação foi verificada no SQLite. Continuam fora do escopo a atomicidade das reservas de assentos e a política de capacidade em concorrência.

## 13. GameHub

`GameCredential` usa `BearerTokenOptions.BearerTokenProtector` e `AuthenticationTicket` oficiais para emitir uma credencial server-side válida por até dois minutos e limitada ao fim da sessão. O `AccessTokenProvider` do cliente .NET a solicita na conexão e reconexão. O cliente recebe apenas o destino comum de UI e os tokens antiforgery de formulário. O bearer do jogo não é enviado ao navegador nem em query string configurada pelo projeto. Em Development, `Authentication__GameHubOrigin` aceita HTTP loopback; o default é `http://localhost:5294`. Fora de Development, configure a origem **HTTPS** confiável do host. Ela é lida da configuração, não do cabeçalho Host ou URL de navegação. Sem destino válido a página não envia a credencial e informa a indisponibilidade. [Autenticação de SignalR](https://learn.microsoft.com/en-us/aspnet/core/signalr/authn-and-authz?view=aspnetcore-10.0).

O hub usa um esquema dedicado, valida sessão na autorização de conexão e repete o check no `OnConnectedAsync`, `JoinGroup`, `JoinBattle` e `RequestSync`. `JoinBattle(code)` derivou GUID e nome do servidor. As antigas entradas de nome/GUID foram removidas e o cliente interno foi ajustado. `GameConnections` guarda apenas a assinatura atual de cada conexão, limpa ao desconectar e revalida cada destino imediatamente antes de publicar por conexão. Sessões inválidas perdem a assinatura e têm a conexão abortada. Se não há tráfego, a conexão pode ficar ociosa, mas a próxima ação ou tentativa de entrega é barrada. A política não retira bytes de uma mensagem em trânsito nem de snapshots já entregues.

O MatchRuntime continua executando o duelo existente e captura a cópia do snapshot sob a trava usada pelas mutações. O hub ainda trabalha com códigos de sala e snapshots completos. Identidade autenticada não significa participação autorizada, e dados privados das cartas só serão projetados na etapa seguinte.

## 14. Classes e métodos criados

| Arquivo | Responsabilidade |
| --- | --- |
| `YuGiOh-Unrestricted.Core/Models/UserSession.cs` | Entidade de autorização da sessão persistida |
| `YuGiOh-Unrestricted.Infrastructure/Security/SessionIdentity.cs` | `UserIdFrom` e `CreatePrincipal` normalizam a interpretação das claims sem tomar valores de formulários |
| `YuGiOh-Unrestricted.Infrastructure/Security/SessionStore.cs` | `ValidateAsync` consulta sessão e conta; `RevokeAsync` grava a revogação de um ID e usuário autenticados |
| `YuGiOh-Unrestricted/Security/AccountService.cs` | Validação de entrada, `RegisterAsync`, `LoginAsync` e `ResetPasswordAsync` com hashing e controle de versão |
| `YuGiOh-Unrestricted/Security/AccountEndpoints.cs` | Cadastro, login, logout, identidade HTTP e remoção de cookies antigos |
| `YuGiOh-Unrestricted/Security/AuthenticationSetup.cs` e `SessionOptions.cs` | Registros do ASP.NET Core, políticas, limites, cookie e configuração de HTTPS, sessões e limite por origem |
| `YuGiOh-Unrestricted/Security/FormProtection.cs` e `YuGiOh-Unrestricted/FormToken.razor` | Validação Minimal API e campo HTML do token emitido pelo antiforgery oficial |
| `YuGiOh-Unrestricted/Security/SessionAuthenticationStateProvider.cs` | Revalidação periódica da sessão de circuito |
| `YuGiOh-Unrestricted/Security/GameCredential.cs` | Resolução do destino configurado e ticket protegido de sessão para o cliente .NET do jogo |
| `YuGiOh-Unrestricted/Security/RecoveryCommand.cs` | Validação do destino, entrada oculta e invocação local da rotina de redefinição |
| `YuGiOh-Unrestricted.Hubs/GameConnections.cs` | Controle de assinaturas e entrega de snapshots condicionada à sessão |

## 15. Classes, métodos e componentes alterados

- `Core/Models/User.cs` inclui estado de recuperação e versão de credencial. `Infrastructure/Data/GameDbContext.cs` expõe sessões, índice e token de concorrência.
- `Program.cs` configura serviços/middlewares e separa login/cadastro/logout da composição do host. `POST /decks/create` recebe o autor da sessão e continua criando `Deck N`. `select-deck`, `ready`, `draw` e `shuffle` retiram o ID de autor do formulário; `move` valida o destino HTTP de redirecionamento.
- `Controllers/LobbyController.cs` revalida a sessão em Create/Join. `GameHub` revalida invocações, deriva identidade e remove assinaturas em `OnDisconnectedAsync`. `MatchRuntime.Broadcast` captura o snapshot e delega distribuição ao filtro por sessão.
- `_Host.cshtml`, `_Imports.razor`, `App.razor`, `MainLayout.razor`, `Login.razor`, `Lobby.razor`, `Decks.razor`, `DeckCreate.razor`, `DeckBuilder.razor`, `ImportCards.razor` e `Battle.razor` integram token, autenticação, renderização autorizada e leitura da identidade. Battle inicia sua conexão somente no render interativo e descarta a conexão ao desmontar. Foram preservados layout, CSS e regras do jogo, com controle de cadastro e mudanças em forms onde necessárias.

## 16. Dependências adicionadas ou removidas

Nenhum pacote ou framework novo. Cookie Authentication, BearerToken, Identity `PasswordHasher`, Data Protection, antiforgery, rate limiter e APIs de autorização SSR/Blazor são do `Microsoft.AspNetCore.App` já usado pela versão modernizada. EF Core 10.0.16, SQLite, SignalR 10.0.16, xUnit/MTP, `global.json`, manifesto `dotnet-ef` e CI da Tarefa 01 permanecem. `AddDbContextFactory` permite que validações de sessão não reutilizem um DbContext em múltiplas operações do circuito.

## 17. Migration gerada e verificação

- `YuGiOh-Unrestricted.Infrastructure/Migrations/20261218032953_SecureAccountSessions.cs` inclui as colunas de `User`, limpa a credencial antiga, marca a recuperação e cria a tabela `UserSessions` com índices e FK em cascata. O designer correspondente foi gerado pelo EF. `Down` também esvazia a coluna de credencial, porque binários antigos a interpretam como senha em texto puro; rollback de schema não restaura senhas.
- O snapshot foi atualizado pelo `dotnet ef migrations add`. As quatro migrations originais e seus designers permaneceram idênticos. `migrations has-pending-model-changes` informou modelo sem divergência. O SQL gerado para a quinta migration foi revisado. O `UPDATE` de limpeza e a criação da tabela fazem parte da atualização da migration.
- `dotnet ef database update` provisionou SQLite vazio em destino explícito temporário. A suíte testa a passagem de um schema anterior para o atual com registros legados, preservando `User.Id`, `Nickname`, a ligação de Deck/DeckCard, dados sintéticos e participantes. As constraints relacionais continuam sendo verificadas. A aplicação da migration histórica `AddMatchPlayers` ainda produz o aviso operacional de PRAGMA fora de transação já registrado na Tarefa 01.

## 18. Testes implementados

| Arquivo | Casos adicionados | Evidência |
| --- | ---: | --- |
| `YuGiOh-Unrestricted.Tests/Integration/AuthenticationTests.cs` | 9 | Cadastro explícito, unicidade e concorrência, validação de entrada, salt/hash diferentes, Unicode sem truncamento, login correto/incorreto/ausente, nenhum cadastro implícito, migração de hash seguro, rejeição de legado/malformado, cookies antigos/adulterados, expiração, recuperação e logout. A identidade pública exclui material de credencial |
| `YuGiOh-Unrestricted.Tests/Integration/ProtectedEndpointsTests.cs` | 9 | POSTs públicos e protegidos conforme contrato, antiforgery ausente/inválido/válido, GET sem gravação de deck, dois participantes com IDs corretos, redirect externo recusado e rate limit |
| `YuGiOh-Unrestricted.Tests/Integration/GameAuthenticationTests.cs` | 2 | Cliente autenticado, forma antiga de `JoinBattle` rejeitada, autoria pelo principal, expiração/revogação, emissão de token negada após invalidação, recusa de nova negociação e ausência de novo snapshot |

Os novos casos exercitam a lógica de credenciais, serviços e integração em xUnit/WebApplicationFactory com SQLite temporário real. Os cenários de transporte do hub usam cliente .NET com transporte LongPolling do TestServer, enquanto o navegador verifica a conexão do jogo no fluxo real. O SQLite operacional do checkout não é usado por nenhum caso.

## 19. Testes de referência adaptados

- `ApplicationTests` preservou a quantidade de casos. Rotas privadas visitadas sem sessão agora verificam a mensagem de autenticação e a negociação anônima do `/gamehub` espera 401, mantendo a oferta pública do circuito Blazor de login. O TestServer passou a usar HTTPS e SQLite por fixture isolada em arquivo, necessário para múltiplas conexões de sessão e de autenticação.
- `MigrationTests` inclui a quinta migration na verificação de histórico. A carga anterior usa INSERTs parametrizados compatíveis com a versão antiga antes de aplicar a atualização, e o caso verifica que a senha legada foi apagada sem perda de GUID, nickname, deck, carta ou participante. Os demais testes da Tarefa 01 continuaram na suíte.

## 20. Compilação

| Comando | Saída | Resultado |
| --- | --- | --- |
| `dotnet build YuGiOh-Unrestricted.sln -c Debug --no-restore` | 0 | 0 warnings e 0 erros |
| `dotnet build YuGiOh-Unrestricted.sln -c Release --no-restore` | 0 | 0 warnings e 0 erros |
| `dotnet ef migrations script 20250919045529_AddMatchPlayers 20261218032953_SecureAccountSessions --project YuGiOh-Unrestricted.Infrastructure --startup-project YuGiOh-Unrestricted --no-build --output <temporário>` | 0 | SQL da atualização analisado |
| `dotnet ef database update --project YuGiOh-Unrestricted.Infrastructure --startup-project YuGiOh-Unrestricted --no-build --connection <SQLite-sintético>` | 0 | Banco novo com cinco migrations |
| `dotnet ef migrations has-pending-model-changes --project YuGiOh-Unrestricted.Infrastructure --startup-project YuGiOh-Unrestricted --no-build` | 0 | Nenhuma mudança pendente |

## 21. Testes automatizados executados

| Rodada | Comando | Executados / aprovados / falhas / ignorados |
| --- | --- | --- |
| Referência inicial | `dotnet test --solution YuGiOh-Unrestricted.sln -c Release` | 28 / 28 / 0 / 0 |
| Debug final | `dotnet test --solution YuGiOh-Unrestricted.sln -c Debug --no-build --no-restore` | 48 / 48 / 0 / 0 |
| Release final | `dotnet test --solution YuGiOh-Unrestricted.sln -c Release --no-build --no-restore` | 48 / 48 / 0 / 0 |

Durante a implementação, a checagem do encerramento do cliente LongPolling foi refinada: o teste aguarda explicitamente `Closed`, verifica a recusa de uma nova negociação com a credencial anterior e só então verifica que a invocação não parte de uma conexão ativa. Um timeout da chamada isolada não é usado como evidência de revogação.

## 22. Auditoria NuGet

`dotnet list YuGiOh-Unrestricted.sln package --vulnerable --include-transitive --format json --no-restore` consultou NuGet e retornou código 0. Nenhum aviso em pacote direto ou transitivo foi reportado para os cinco projetos, sem supressões adicionadas. A tarefa não mudou os pacotes. O resultado vale para o grafo e feed consultados na data desta execução.

## 23. Navegador

Edge headless em Windows x64, host ASP.NET Core 10.0.16 em ambiente Development isolado, no endereço loopback, com um SQLite temporário novo. O tempo de revalidação do circuito foi configurado em 2 segundos para a confirmação em múltiplas abas, respeitando a mesma lógica usada pelo intervalo padrão de 15 segundos. Foram usados dois contextos independentes, uma aba adicional compartilhando a sessão do primeiro contexto e um viewport de login de 390 × 844. As credenciais, a carta e a imagem de fixture eram sintéticas. Nenhum dado ou serviço de cartas externo foi usado.

| Rodada | Cenários observados | Situação |
| --- | --- | --- |
| Home | Página inicial e navegação básica | Aprovado |
| Cadastro e login | Cadastro explícito e login da primeira conta, nickname exibido, navegação ao lobby | Aprovado |
| Importação | Sessão autenticada, leitura de JSON de teste e mensagem de conclusão | Aprovado |
| Decks | Criação por POST, consulta, busca/detalhes, inclusão, cópia, remoção e rename | Aprovado |
| Segunda conta | Segundo contexto, cadastro, login e deck separado | Aprovado |
| Sala e início | Criação por usuário A, entrada de B, escolha de decks, Ready e campo nos dois contextos | Aprovado |
| Ações sincronizadas | Moeda, dado, LP, embaralhamento, compra, colocação em slot, movimento para cemitério e leitura do cemitério | Aprovado |
| Reconexão ordinária e logout em abas | Retorno ao tabuleiro por nova navegação com sessão válida. Uma aba saiu, outra foi revalidada e perdeu o acesso. O outro jogador continuou autenticado na sala | Aprovado |
| Login móvel | Exibição do formulário em 390 × 844 | Aprovado |

Foram observadas conexões do circuito `/_blazor` e sincronização do jogo entre os contextos. Não houve erro inesperado do JavaScript ou do circuito. O browser reportou o 404 já conhecido para o favicon ausente. No banco sintético, a leitura de agregados encontrou dois participantes distintos, ambos com GUID e nickname correspondentes à conta registrada, e a sessão do primeiro contexto revogada. O teste de reconexão foi reentrada e restabelecimento pelo fluxo ordinário, sem simular queda de rede ou infraestrutura distribuída. Capturas e logs do harness ficaram em pasta temporária e não fazem parte do relatório.

## 24. Preservação dos bancos originais

Os originais `YuGiOh-Unrestricted/game.db`, `game.db-wal` e `game.db-shm` foram localizados e comparados por SHA-256 antes e depois. Os três hashes coincidiram e os três caminhos continuam ignorados. Nenhum foi aberto pelo EF, pelo host de testes, pelo navegador ou pelo comando de recuperação. Nenhuma linha da base original foi lida. A comparação de integridade leu bytes para calcular hashes, sem divulgar os hashes ou conteúdos na entrega. O índice Git permaneceu idêntico ao baseline.

## 25. Riscos e limitações remanescentes

- É necessário autorizar o titular de cada deck, validar assentos e comandos de duelo, projetar snapshots por destinatário e definir o papel de operador do catálogo. O hub ainda difunde o objeto completo aos assinantes de sala autenticados. Autenticação do autor de um POST não valida seu direito sobre o card, deck ou destino.
- A migração apaga o valor ativo na tabela, mas não reescreve o histórico Git, backups, snapshots, dumps, arquivos SQLite antigos ou restos físicos de páginas/WAL. Trate qualquer credencial presente nessas cópias como comprometida. O operador precisa cuidar da retenção e da recuperação por verificação humana, sem voltar a aceitar senhas antigas.
- As proteções e o limitador estão voltados ao processo atual. TLS, proxy confiável, key ring seguro, dinâmica de múltiplas instâncias, intervalo de revalidação e capacidade do host exigem validação conforme a implantação real. Não houve deploy, pentest externo, carga ou teste de interrupção abrupta. A automação validou o método de reset que o CLI chama, sem operar uma conta real.
- O layout de autenticação é simples e não oferece recuperação pública, MFA ou formas adicionais de identificação. A confirmação genérica de cadastro reduz sinal direto de existência, embora um sistema que permita cadastro público ainda tenha comportamento observável após um subsequente login bem-sucedido.

## 26. Decisões e matriz de resolução

Foi evitado o Identity completo porque o projeto mantém IDs, nicknames e tabelas existentes. Foram reutilizados os mecanismos oficiais de hashing, cookie, bearer, autorização, antiforgery e circuito. A escolha de sessão persistida permite revogação explícita de um navegador. O versionamento da credencial invalida todas as suas sessões em recuperação. Formulários foram preservados com token emitido pelo host e as operações mutáveis que dependem de identidade foram direcionadas a POST.

| ID | Estado | Justificativa |
| --- | --- | --- |
| I01 | RESOLVIDO | Hash oficial para novas credenciais, migration corta a autenticação legada e recuperação exige nova senha. Cópias históricas seguem no âmbito de I06 |
| I02 | RESOLVIDO | Claims em cookies protegidos e sessões expiradas/revogadas rejeitadas por HTTP, circuito e hub |
| I03 | PARCIALMENTE RESOLVIDO | Decks requerem login; propriedade de cada deck não é verificada em todas as operações |
| I04 | PARCIALMENTE RESOLVIDO | POSTs e hub autenticados derivam o autor de claims; participação e permissões específicas ainda abertas |
| I05 | NÃO RESOLVIDO | A revogação retira acesso a novas atualizações, mas o snapshot de estado permanece completo para membros autenticados da assinatura |
| I06 | PARCIALMENTE RESOLVIDO | Os arquivos seguem ignorados e intactos. Histórico Git não foi reescrito |
| I07 | RESOLVIDO | Novos registros de lobby têm IDs e nicknames canônicos, verificados com dois jogadores. Nenhuma correção retroativa do conteúdo original |
| I24 | PARCIALMENTE RESOLVIDO | 48 casos passam. Testes de propriedade, privacidade, cenários de carga e ambiente distribuído seguem pendentes |
| I26 | RESOLVIDO | Antiforgery efetivo, criação de deck por POST, redirect local, cookies seguros, HTTPS/HSTS configurados e 401/403. Infraestrutura final de produção permanece fora do escopo |
| I34 | PARCIALMENTE RESOLVIDO | Importação exige sessão válida, mas a política de operador não foi definida nesta tarefa |

## 27. Critérios individualizados

| Critério | Resultado | Evidência |
| --- | --- | --- |
| Senhas novas protegidas em repouso | ATENDIDO | PasswordHasher V3 e teste de salt distinto |
| Credenciais legadas rejeitadas | ATENDIDO | Migration e teste de autenticação legada |
| Recuperação segura das contas legadas | ATENDIDO | Entrada local operada e reset verificado sobre usuários sintéticos |
| Cadastro e login funcionais | ATENDIDO | Requisições de integração e duas sessões no Edge |
| Sem criação implícita | ATENDIDO | Tentativa de login com apelido desconhecido deixa a base vazia |
| Autenticação oficial ASP.NET Core | ATENDIDO | Cookie/Bearer e PasswordHasher oficiais |
| Cookies legados sem autoridade | ATENDIDO | Antigos cookies recusados e eliminados no login/logout |
| Claims verificáveis | ATENDIDO | Ticket protegido e verificação com sessão persistida |
| Expiração | ATENDIDO | Expiração absoluta testada em HTTP e hub |
| Revogação | ATENDIDO | Logout persiste revogação e reset invalida a versão anterior |
| Logout funcional | ATENDIDO | Testes de replay defensivos e logout em múltiplas abas |
| Sessões inválidas impedidas de operar | ATENDIDO | 401/403 e verificação ao enviar/receber jogo |
| Identidade Blazor e HTTP coerentes | ATENDIDO | Nickname exibido, GUID da sessão e persistência de lobby |
| GameHub autentica usuário | ATENDIDO | Negociação, entrada legítima e assinatura antiga rejeitada no teste |
| Participantes novos com dados corretos | ATENDIDO | Dois jogadores sintéticos e leitura agregada |
| Anônimo impedido em endpoints privados | ATENDIDO | Casos de POST sem sessão e negociação do hub |
| Antiforgery efetivo | ATENDIDO | Casos sem token, com token errado e token correto |
| Aplicação pelo navegador | ATENDIDO | Edge na porta local isolada |
| Fluxos normais de duelo | ATENDIDO | Preparação, início, ações e sincronização |
| Migrations originais intactas | ATENDIDO | Comparação do diff e teste de atualização |
| Bancos originais intactos | ATENDIDO | Hashes e índice idênticos |
| Debug e Release sem warnings ou erros | ATENDIDO | Logs de build final |
| 28 casos anteriores mantidos/adaptados | ATENDIDO | Referência e lista de adaptações |
| Novos testes aprovados | ATENDIDO | 20 novos casos e 48 aprovados |
| Sem novos avisos NuGet sem justificativa | ATENDIDO | Consulta direta e transitiva com zero avisos |
| Relatórios sem credenciais e dados sensíveis | ATENDIDO | Somente contagens, caminhos relativos e decisões |
| Sem commit ou push | ATENDIDO | HEAD e índice iguais ao início |

## 28. Git e revisões finais

Branch `Codex`, HEAD `2510f5b49047e14df45fe228fd3a566aa48ada62`, sem alteração de commits ou índice. O status final mostra 20 arquivos rastreados modificados no working tree e 19 arquivos novos ainda não rastreados. A comparação específica das quatro migrations antigas e o `git diff --check` foram conferidos. A Tarefa 01 e os arquivos ignorados do SQLite foram preservados.

A revisão de segurança confrontou a política escrita com handlers, claims, cookie, hash, logs e a entrega do hub. A revisão funcional comparou os 28 casos de referência, execução dos 48 casos finais, bancos sintéticos e testes de duas sessões em navegador. A revisão de escopo checou o índice, os recursos visuais, as dependências, os três SQLite originais e a ausência de commit/push. A **Tarefa 02 está concluída** para autenticação e gerenciamento de sessão. A autorização por recurso e a filtragem de dados do duelo seguem delimitadas para a tarefa seguinte.
