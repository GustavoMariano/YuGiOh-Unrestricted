# Tarefa 01 · Modernização da base técnica

## 1. Resumo executivo

A solução migrou de `net7.0` para **.NET 10 LTS**, com ASP.NET Core, SignalR Client e EF Core SQLite alinhados em **10.0.16**. Os quatro projetos originais continuam na solução. O quinto projeto reúne testes xUnit. O host Blazor Server atende o navegador pelo circuito existente, e GameHub e MatchRuntime mantêm os contratos e as operações de duelo auditados.

Debug e Release compilaram com zero warnings e erros. Passaram **28 testes automatizados** e **oito cenários de navegador** no runtime nativo 10.0.16. A consulta NuGet de pacotes diretos e transitivos retornou zero advisories para a resolução atual. Os três arquivos SQLite originais perderam apenas o rastreamento no índice. Os hashes SHA-256 e os tamanhos permaneceram iguais.

## 2. Comparativo .NET 10 e .NET 11

| Critério | .NET 10 | .NET 11 |
| --- | --- | --- |
| Canal e ciclo oficial | LTS estável desde 11/11/2025, patch 10.0.16, suporte até 14/11/2028 | STS estável desde 10/11/2026, patch 11.0.1, suporte até 14/11/2028 |
| SDK e execução | SDK 10.0.405 e runtimes incluídos no pacote oficial. Runtime 10.0.16 já constava na máquina. O SDK exato foi extraído no temporário | SDK 11.0.101 e runtimes 11.0.1 já instalados. A disponibilidade local por si só não altera a escolha |
| ASP.NET Core, Blazor Server e SignalR | Mantêm hospedagem existente. Cliente 10.0.16 e API de servidor do framework compartilhado | Mantêm a mesma arquitetura, com uma geração adicional de runtime e versões de pacotes a validar |
| EF Core, SQLite e testes | Provider, EF Design, CLI e Mvc.Testing 10.0.16. Compatibilidade comprovada por build, migrations e smoke | Provider e pacotes ASP.NET Core 11.0.1 publicados. Compatibilidade específica com o projeto não foi exercitada |
| Adaptações e risco | Salto sobre três versões do alvo. Asset de bootstrap Blazor passa a ser servido pelo manifesto de ativos; Router mantém comportamento efetivo sem a propriedade obsoleta | Acrescenta mudanças de mais uma versão principal. Nenhum recurso da tarefa depende desse salto adicional |
| Navegador e manutenção | Mesmo modelo de circuito, jogo e URLs. Fluxos verificados com duas sessões Edge e login móvel | Navegador continua sendo o cliente previsto. Mesmos fluxos exigiriam nova execução de validação |

A escolha mantém a linha preferida pelo proprietário, entrega os recursos exigidos e limita o salto de versão ao necessário. As duas versões têm a mesma data de fim de suporte na tabela consultada. O SDK oficial 10.0.405 para Windows x64 foi baixado como ZIP, verificado pelo SHA-512 publicado e extraído fora do repositório, sem instalação global. [Política oficial .NET](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core), [distribuição .NET 10](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), [distribuição .NET 11](https://dotnet.microsoft.com/en-us/download/dotnet/11.0).

Foram examinadas as mudanças do ASP.NET Core (ativos e componentes hospedados), EF Core 8–10 (SQL e semântica de consultas, migrations, lock SQLite e detecção de modelo pendente) e as APIs modernas do SignalR. Os testes cobrem as consultas SQL relevantes do projeto e as migrations sem desligar a verificação do snapshot. [ASP.NET Core 10](https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-10.0?view=aspnetcore-10.0), [EF Core 8](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-8.0/breaking-changes), [EF Core 9](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-9.0/breaking-changes), [EF Core 10](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-10.0/breaking-changes), [SignalR no framework compartilhado](https://learn.microsoft.com/en-us/aspnet/core/signalr/version-differences?view=aspnetcore-10.0).

## 3. Estado inicial e final

| Item | Inicial | Final |
| --- | --- | --- |
| Git | Branch `Codex`, commit `2fdbf73099d50c97f51f6705c0ce27aaf08530a2`, área de trabalho e índice limpos | Mesma branch e commit. Alterações locais descritas na seção 17 |
| Diferença da auditoria | A auditoria registrou `master`. A branch `Codex` já existia na abertura da tarefa com o mesmo commit e sem diff em relação à versão auditada | Implementação deliberadamente limitada à Tarefa 01 |
| SDK | Apenas 11.0.101 no caminho de instalação global | SDK 10.0.405 em pasta temporária. `global.json` exige a faixa 10.0.4xx com correções compatíveis e SDK estável |
| Runtimes x64 constatados | .NET e ASP.NET Core 5.0.17, 6.0.36, 8.0.34, 9.0.23, 10.0.16 e 11.0.1. Sem runtime 7 | Os testes e host publicado usaram .NET e ASP.NET Core 10.0.16 |
| Execução e arquivos | Nenhum processo do host do projeto foi localizado. `game.db`, `game.db-shm` e `game.db-wal` existiam e estavam rastreados | Host publicado e bancos de validação em temporário. Os três originais continuam físicos e ignorados |
| Alvos e projetos | 4 projetos `net7.0` | 4 originais + 1 de testes em `net10.0` |
| Pacotes | EF e cliente SignalR 7.0.9, servidor SignalR 1.2.0. 71 pares pacote/versão na auditoria | EF e cliente SignalR 10.0.16, servidor via framework. 89 pares pacote/versão incluindo testes |
| Warnings | NETSDK1138 e CS8602 na auditoria | Zero em Debug e Release |
| Testes | Zero testes da solução, oito smoke checks históricos | 28 automatizados e oito cenários de navegador nesta tarefa |

## 4. Dependências

| Pacote ou referência | Anterior | Atual | Operação e justificativa |
| --- | --- | --- | --- |
| `Microsoft.AspNetCore.SignalR.Client` | 7.0.9 | 10.0.16 | Atualizado no Web. Battle ainda usa o cliente .NET para o GameHub |
| `Microsoft.AspNetCore.SignalR` | 1.2.0 | Framework `Microsoft.AspNetCore.App` 10 | Hubs passou a usar `FrameworkReference`. A referência antiga fornecia `Hub` e `IHubContext` ao projeto de biblioteca |
| `Microsoft.AspNetCore.SignalR.Core` | 1.2.0 | Removido | Infrastructure não hospeda nem instancia o hub. Web carrega ASP.NET Core pelo Web SDK e Hubs tem sua própria referência moderna |
| `Microsoft.EntityFrameworkCore` | 7.0.9 | 10.0.16 | Atualizado em Web e Infrastructure, que chamam APIs EF diretamente |
| `Microsoft.EntityFrameworkCore.Sqlite` | 7.0.9 | 10.0.16 | Atualizado em Infrastructure. Mantém SQLite real e alinha provider com EF |
| `Microsoft.EntityFrameworkCore.Design` | 7.0.9 em Web e Infrastructure | 10.0.16 no Web | Projeto de startup carrega os serviços de design. A execução do CLI com destino Infrastructure comprovou a remoção da referência duplicada |
| `Microsoft.EntityFrameworkCore.Tools` | 7.0.9 | Removido | O fluxo de migrations documentado usa o CLI local `dotnet-ef` |
| `dotnet-ef` | Sem manifesto | 10.0.16 | Ferramenta local reproduzível, alinhada ao design e ao provider |
| `Microsoft.AspNetCore.App.Internal.Assets` | Ausente no grafo auditado | Seleção automática pelo SDK .NET 10 | Fornece ativos estáticos de Blazor, incluindo o bootstrap que o host mapeia |
| `Microsoft.AspNetCore.Mvc.Testing` | Ausente | 10.0.16 | `WebApplicationFactory<Program>` e TestServer no projeto de testes |
| `xunit.v3` | Ausente | 4.0.4 | Suíte executada com Microsoft.Testing.Platform, sem adaptadores VSTest adicionais |

O [inventário NuGet](tarefa-01-dependencias.json) inclui os dois grafos por projeto e os avisos da auditoria de referência. No inventário final, Web resolve 31 transitivas, Infrastructure 19, Hubs 12, Core zero e Tests 67. As quantidades por projeto se sobrepõem. SQLitePCLRaw foi atualizado transitivamente para 2.1.14, sem forçar versões isoladas de bibliotecas de serialização ou do binário SQLite.

## 5. Arquivos

| Alterado | Finalidade |
| --- | --- |
| `.gitignore` | Ignorar SQLite, sidecars, backups com extensões de banco e resultados locais de teste |
| `README.md` | Stack, importação real, provisionamento, execução, testes e limitações em inglês |
| `README.pt-BR.md` | Mesmas instruções em português |
| `YuGiOh-Unrestricted.sln` | Incluir Tests em Debug/Release Any CPU, preservando os quatro projetos e configurações originais |
| `YuGiOh-Unrestricted.Core/YuGiOh-Unrestricted.Core.csproj` | Alvo `net10.0` |
| `YuGiOh-Unrestricted.Hubs/YuGiOh-Unrestricted.Hubs.csproj` | Alvo e referência ao shared framework |
| `YuGiOh-Unrestricted.Infrastructure/YuGiOh-Unrestricted.Infrastructure.csproj` | Alvo e EF/SQLite alinhados, remoção de pacotes legados/redundantes |
| `YuGiOh-Unrestricted/YuGiOh-Unrestricted.csproj` | Alvo e dependências Web |
| `YuGiOh-Unrestricted/Program.cs` | Mapear ativos estáticos e expor o tipo de entrada para o test host |
| `YuGiOh-Unrestricted/App.razor` | Remover propriedade obsoleta do Router que não tinha efeito |
| `YuGiOh-Unrestricted/Pages/Battle.razor` | Resolver nulabilidade do botão Ready sem mudar condições funcionais |

| Criado | Finalidade |
| --- | --- |
| `global.json` | Seleção explícita de SDK e runner MTP |
| `.config/dotnet-tools.json` | `dotnet-ef` local alinhado ao EF Core |
| `.github/workflows/ci.yml` | Restore, build Release e execução de testes no GitHub Actions |
| `YuGiOh-Unrestricted.Tests/YuGiOh-Unrestricted.Tests.csproj` | Projeto xUnit de aplicação e persistência |
| `YuGiOh-Unrestricted.Tests/Unit/DeckRulesTests.cs` | Regras atuais de composição |
| `YuGiOh-Unrestricted.Tests/Integration/ApplicationTests.cs` | Host, rotas, asset de bootstrap, serviços e endpoints SignalR |
| `YuGiOh-Unrestricted.Tests/Integration/DeckServiceTests.cs` | Persistência, regras e erros de DeckService |
| `YuGiOh-Unrestricted.Tests/Integration/CardServiceTests.cs` | Consulta e filtros de CardService |
| `YuGiOh-Unrestricted.Tests/Persistence/MigrationTests.cs` | Migrations, atualização, dados, constraints e cascatas |
| `YuGiOh-Unrestricted.Tests/Persistence/SqliteTestDatabase.cs` | Helper de conexão SQLite real independente por caso |
| `docs/tarefa-01-modernizacao.md` | Este relatório |
| `docs/tarefa-01-dependencias.json` | Inventários e comparação NuGet estruturados |

Removidos **exclusivamente do índice** com `git rm --cached`: `YuGiOh-Unrestricted/game.db`, `YuGiOh-Unrestricted/game.db-wal` e `YuGiOh-Unrestricted/game.db-shm`. Nenhum arquivo físico foi removido do repositório na tarefa. As exclusões aparecem no diff staged. Alterações de código e novos arquivos não foram adicionados ao índice.

## 6. Alterações técnicas

- **Core.** O alvo do projeto mudou. `DeckRules` e os modelos originais mantêm a implementação.
- **Infrastructure.** O provider SQLite e o runtime EF foram atualizados. `GameDbContext`, as entidades, as quatro migrations e o snapshot original permanecem com conteúdo idêntico ao commit base.
- **Hubs.** A referência ao framework fornece `Hub`, `IHubContext` e os demais tipos de servidor usados por GameHub e MatchRuntime. Métodos, grupos e mensagens não foram alterados.
- **Web.** `Program.cs` agora chama `MapStaticAssets()` para o bootstrap `/_framework/blazor.server.js`, que retornava 404 no primeiro smoke da migração. `UseStaticFiles()` continua presente. Também foi declarada a classe parcial `Program` usada pelo test host. `App.razor` deixou de configurar `Router.PreferExactMatches`, propriedade obsoleta sem efeito no .NET 10. O trecho Ready de `Battle.razor` habilita o botão apenas para jogador identificado, com deck não vazio e ainda não pronto. Os rótulos e a condição funcional de bloqueio foram preservados.
- **Tests.** `WebApplicationFactory` usa ambiente Testing, ativa ativos estáticos do build para testar o bootstrap real e substitui a string de conexão por SQLite em memória com FK habilitada. Os testes relacionais mantêm sua própria conexão SQLite aberta pelo período do caso.

## 7. Testes automatizados

| Classe | Casos | Cobertura |
| --- | ---: | --- |
| `DeckRulesTests` | 3 | Terceira cópia, 50ª carta, recusa das excedentes, remoção, contagem e carta ausente |
| `DeckServiceTests` | 5 | Criar/listar por dono, buscar, renomear, limite de três decks, composição, ausência de deck, inclusão/remoção persistidas |
| `CardServiceTests` | 7 | Busca por GUID interno, inexistente, nome completo/parcial, tipo, filtros combinados, resultado vazio e ordenação |
| `MigrationTests` | 4 | Banco novo, snapshot, migrations, preservação de dados na atualização, unicidade/FK e cascatas efetivas |
| `ApplicationTests` | 9 | Cinco páginas/rotas públicas, asset JavaScript, resolução de DI/EF, negociação em `/_blazor` e `/gamehub` |
| **Total** | **28** | **28 aprovados, zero reprovados e zero ignorados** |

Um primeiro teste no runner padrão VSTest foi recusado pelo MTP do xUnit no SDK 10. O runner nativo foi selecionado em `global.json`, removendo os adaptadores redundantes. O teste adicional do bootstrap primeiro evidenciou a diferença entre o asset gerado e o web root físico no ambiente Testing. O host de testes passou a carregar o manifesto do build. Nenhum teste depende de `EnsureCreated`, EF InMemory, conta real ou serviço externo. Não foi medida cobertura estrutural. [Execução com Microsoft.Testing.Platform](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-test-mtp), [xUnit v3 com MTP](https://xunit.net/docs/getting-started/v3/microsoft-testing-platform).

## 8. Compilação e comandos

| Comando final | Saída | Resultado |
| --- | ---: | --- |
| `dotnet restore YuGiOh-Unrestricted.sln -p:NuGetAuditMode=all` | 0 | Dependências dos cinco projetos restauradas, sem warning de NuGet |
| `dotnet tool restore` | 0 | EF CLI 10.0.16 restaurado do manifesto |
| `dotnet build YuGiOh-Unrestricted.sln -c Debug --no-restore` | 0 | 0 warnings, 0 erros |
| `dotnet build YuGiOh-Unrestricted.sln -c Release --no-restore` | 0 | 0 warnings, 0 erros |
| `dotnet test --solution YuGiOh-Unrestricted.sln -c Debug --no-build --no-restore` | 0 | 28/28 aprovados |
| `dotnet test --solution YuGiOh-Unrestricted.sln -c Release --no-build --no-restore` | 0 | 28/28 aprovados |
| `dotnet publish YuGiOh-Unrestricted/YuGiOh-Unrestricted.csproj -c Release --no-build --no-restore -o <temporário>` | 0 | Artefato isolado para validar navegador, sem banco original |
| `dotnet ef migrations has-pending-model-changes --project YuGiOh-Unrestricted.Infrastructure --startup-project YuGiOh-Unrestricted --no-build` | 0 | Modelo e snapshot sem mudanças pendentes |

NETSDK1138 foi eliminado com o alvo suportado. O CS8602 foi resolvido pela expressão de padrão do botão Ready. A remoção da propriedade sem efeito do Router corrigiu o CS0618 introduzido na migração. Não foram adotados `NoWarn`, null-forgiving para esse warning, supressões de advisories ou desativação de nullable.

## 9. Segurança das dependências

| Dependência da auditoria | Resolução antiga e advisory | Resultado final no grafo |
| --- | --- | --- |
| `Microsoft.AspNetCore.Http.Connections` | 1.2.0, alta | Versão antiga removida com a pilha legada. [GHSA-67wp-ghc2-fw2g](https://github.com/advisories/GHSA-67wp-ghc2-fw2g) |
| `Microsoft.AspNetCore.WebUtilities` | 2.3.0, moderada | Versão antiga removida com as referências legadas. [GHSA-6527-9fp8-r4x6](https://github.com/advisories/GHSA-6527-9fp8-r4x6) |
| `Newtonsoft.Json` | 11.0.2, alta | Versão antiga removida. [GHSA-5crp-9r3c-p9vr](https://github.com/advisories/GHSA-5crp-9r3c-p9vr) |
| `SQLitePCLRaw.lib.e_sqlite3` | 2.1.4, alta | Resolvido em 2.1.14 via EF Core SQLite. [GHSA-2m69-gcr7-jv3q](https://github.com/advisories/GHSA-2m69-gcr7-jv3q) |
| `System.Text.Json` | 7.0.0, alta | Versão antiga removida. O runtime .NET 10 fornece a API usada pelo aplicativo. [GHSA-hh2w-p6rv-4g7w](https://github.com/advisories/GHSA-hh2w-p6rv-4g7w) |

O comando `dotnet list YuGiOh-Unrestricted.sln package --vulnerable --include-transitive --format json --no-restore` retornou 0 e consultou o feed oficial NuGet. **Cinco avisos distintos na resolução anterior, zero na atual, zero novos reportados.** O resultado é específico da consulta realizada e não avalia defeitos de segurança do aplicativo, ferramentas globais nem exploração. A auditoria transitiva e o inventário sem filtro tiveram saídas válidas. [Comparação estruturada](tarefa-01-dependencias.json).

## 10. Banco de dados

Foram aplicadas as quatro migrations a um SQLite vazio por `dotnet ef database update`, com `--connection` apontando explicitamente para um banco temporário e novo. O mesmo caminho preparou o banco da validação de navegador. No teste de versão anterior, a migração parou em `20250919044930_AddMatches`, inseriu contas, deck, carta e participante em `MacthcPlayers`, aplicou a última migration e confirmou dados e quatro entradas no histórico. Em uma base separada, criada pelo helper da auditoria com **EF Core 7.0.9** e as quatro migrations, o EF 10 reconheceu o histórico e preservou o registro de teste. `PRAGMA integrity_check` retornou `ok` e `PRAGMA foreign_key_check` não apontou órfãos.

Os testes validaram PK por GUID, FKs, unicidade de nickname, relacionamentos e cascatas de usuários, decks, cartas, partidas e participantes. O teste de modelo pendente passou. O SQL de `AddMatchPlayers` entre a terceira e a quarta migration foi revisado: renomeia, reconstrói a tabela e copia os campos antes de substituir a estrutura antiga. O provider emite um **aviso operacional** sobre `PRAGMA foreign_keys=0` fora da transação nessa migration histórica. A aplicação e a preservação de dados sintéticos passaram, sem alterar migrations, modelo ou snapshot.

Os três arquivos físicos originais foram comparados por SHA-256 antes e depois da operação no índice e na revisão final. Eles nunca foram destinos dos comandos EF, do test host ou do navegador. Seus conteúdos e seus hashes não constam no relatório. A retirada do índice não altera as cópias antes registradas no histórico Git.

## 11. Validação no navegador

Execução local do artefato Release publicado em pasta temporária, ASP.NET Core e .NET **10.0.16**, restrito a loopback. O host aceitou apenas correções da mesma versão do runtime. Edge headless, perfis e armazenamento isolados, dois contextos desktop independentes e login verificado em 390 × 844. O catálogo recebeu um JSON sintético e arte de teste embutida, sem baixar imagens ou cartas externas.

| Cenário | Resultado observado |
| --- | --- |
| Página inicial | Aprovado. Home e a navegação carregaram, com resposta 200 para `/_framework/blazor.server.js` |
| Login e lobby | Aprovado. Cadastro/login por form, cookies locais, redirecionamento e ações de lobby renderizadas |
| Importação | Aprovado. InputFile recebeu `NewCards.json` e o status anunciou conclusão |
| Criação e edição de deck | Aprovado. Lista, criação, busca, detalhe, inclusão, aumento/remoção de cópia e alteração de nome |
| Segundo jogador | Aprovado. Conta e deck em contexto separado do navegador |
| Sala e início | Aprovado. Criação, entrada por código, escolha de deck, Ready e tabuleiro em ambos os contextos |
| Duelo e sincronização | Aprovado. Moeda, dado visto pelo outro jogador, LP sincronizado, shuffle, compra, colocação, envio ao cemitério e leitura da zona |
| Login móvel | Aprovado em 390 × 844, sem alterações de responsividade |

Na rodada final foram observados WebSockets de `/_blazor` e nenhum erro de JavaScript ou do circuito. O navegador solicitou o favicon implícito, ausente nos ativos originais, e recebeu 404. A negociação separada do `/gamehub` foi coberta no test host e a sincronização de ações no navegador confirmou o canal de jogo. Também foi verificada resposta 200 para o script Blazor com `dotnet run` no perfil HTTP de desenvolvimento. Reentrada ordinária decorrente de navegação entre páginas foi exercitada. Desconexão forçada, reconexão sob falha e carga simultânea ficaram fora desta validação. As capturas e logs de execução ficaram no ambiente temporário. A consulta agregada ao banco sintético confirmou 1 carta, 2 contas, 2 decks, 2 vínculos de composição, 1 sala, 2 participantes e zero violações de FK.

## 12. Integração contínua

`.github/workflows/ci.yml` usa Ubuntu, `checkout`, `setup-dotnet` com `global.json`, restauração de dependências, build do Release e os testes sem novo build. O workflow tem permissão de somente leitura de conteúdo. Nenhuma etapa configura deployment, publicação remota ou instalações nos computadores dos jogadores. Os comandos da suíte passaram localmente com o SDK especificado. A execução hospedada do workflow e o runner Linux permanecem sem verificação, pois nenhum commit ou push foi realizado.

## 13. Matriz de resolução

| ID | Estado | Evidência |
| --- | --- | --- |
| I06 | PARCIALMENTE RESOLVIDO | Arquivos retirados apenas do índice, regras de ignore verificadas e base nova reproduzível. O histórico Git contém as versões anteriores por definição do escopo |
| I12 | RESOLVIDO | Consulta NuGet bem-sucedida com zero avisos na resolução atual. As cinco versões notificadas foram substituídas ou eliminadas |
| I13 | RESOLVIDO | Todos os projetos em .NET 10 LTS, SDK oficial e host funcional no runtime nativo |
| I24 | PARCIALMENTE RESOLVIDO | Suíte existe, 28 casos passam e CI configurada. Cobertura futura inclui contratos defensivos, reconexão e concorrência |
| I33 | RESOLVIDO | Condição Ready sem desreferência ambígua, compilação com zero CS8602 e preparação de duelo observada no navegador |

## 14. Problemas encontrados e cenários futuros

- A migração histórica `AddMatchPlayers` executa uma fase SQLite fora da transação para reconstruir tabela. O aviso é operacional. O teste de atualização preservou registros e aplicou a FK, mas falha abrupta durante a reconstrução exige planejamento de recuperação. Nenhuma migration original foi reescrita.
- O favicon implícito retorna 404 quando solicitado pelo navegador. A identidade visual ficou fora desta tarefa.
- Os defeitos já auditados requerem casos de regressão na etapa de correção: senha armazenada com proteção, sessão verificável por requisição, acesso a deck limitado ao proprietário, ações de duelo limitadas ao participante autorizado, snapshots sem exposição de cartas ocultas e identidades corretas no lobby.
- A integridade de duelo exige casos futuros para preservação de cartas ao mover, verificação de estados simultâneos, descarte de conexões, reconexão e encerramento de partida. A suíte atual não trata os defeitos conhecidos como contratos a preservar.
- O CLI continua com a diferença auditada de default físico de `Cards.CardId` no esquema migrado em relação ao modelo EF direto. O provisionamento documentado aplica migrations. Não se alterou o modelo nesta tarefa.

## 15. Decisões técnicas

1. Usar .NET 10 LTS com versão patch de ASP.NET Core e EF correspondente. `global.json` fixa a faixa 10.0.4xx e permite só SDKs estáveis compatíveis desse feature band.
2. Preservar o host Blazor Server e a divisão Web/Core/Infrastructure/Hubs. Mapear o ativo de framework pelo mecanismo introduzido no ASP.NET Core sem converter o modelo de hospedagem.
3. Obter o servidor SignalR pelo framework compartilhado e manter pacote de cliente .NET onde Battle o consome. Não carregar API antiga em Infrastructure.
4. Provisionar por CLI EF local. Manter Design no startup e validar o fluxo com alvo Infrastructure. Nenhuma migration de compatibilidade foi necessária.
5. Usar xUnit/MTP e WebApplicationFactory numa única biblioteca de testes, com SQLite real em memória. Usar arquivos temporários separados para validação do provisionamento, atualização e navegador.
6. Limitar a higiene Git à remoção no índice e ignore de artefatos. Proteger as cópias locais já existentes e documentar as cópias históricas.

## 16. Critérios de aceitação

| Critério | Estado |
| --- | --- |
| Escolha .NET 10/11 fundamentada em documentação oficial | ATENDIDO |
| Quatro projetos originais alinhados | ATENDIDO |
| Projeto de testes em framework compatível | ATENDIDO |
| Execução direta pelo navegador em runtime nativo | ATENDIDO |
| Blazor Server e SignalR funcionais | ATENDIDO |
| Frameworks e dependências atualizados | ATENDIDO |
| Referências legadas reavaliadas | ATENDIDO |
| Debug sem erros | ATENDIDO |
| Release sem erros | ATENDIDO |
| Warnings anteriores resolvidos | ATENDIDO |
| Ausência de supressões artificiais | ATENDIDO |
| Auditoria NuGet direta e transitiva executada | ATENDIDO |
| Documentação de advisories remanescentes | ATENDIDO · nenhum reportado na resolução consultada |
| Suíte integrada à solução | ATENDIDO |
| Descoberta e execução de testes | ATENDIDO |
| Aprovação de todos os casos implementados | ATENDIDO |
| Migrations e snapshot originais preservados | ATENDIDO |
| Banco SQLite novo provisionado | ATENDIDO |
| Bancos originais intactos | ATENDIDO |
| Bancos, sidecars e backups cobertos por ignore | ATENDIDO |
| Documentação atualizada nos dois idiomas | ATENDIDO |
| Ausência de regressão conhecida da migração nos fluxos verificados | ATENDIDO |
| Mudanças limitadas à tarefa | ATENDIDO |
| Nenhum commit ou push | ATENDIDO |

A execução no GitHub e o Linux hospedado ficam registrados como **NÃO VERIFICADOS**, separadamente dos critérios de criação da CI e de execução local.

## 17. Estado final do Git

Branch `Codex`. Commit `2fdbf73099d50c97f51f6705c0ce27aaf08530a2`. O status final contém 11 arquivos rastreados modificados no working tree, 12 arquivos novos ainda não rastreados e três operações staged de retirada do índice. `git diff --check` passou. O diff específico das migrations está vazio. O resumo de alterações por arquivo está na seção 5. Não houve commit, push, troca de branch nem reescrita do histórico.

## 18. Conclusão

**CONCLUÍDA.** A base técnica passou pelas verificações de compilação, dependências, testes, migrations e navegador exigidas nesta etapa. Permanecem no backlog os defeitos de autorização, sessão, integridade multiplayer e outras lacunas de teste já mapeadas. O histórico Git ainda pode conter os SQLite antes rastreados. A CI está configurada e seus comandos passaram no ambiente local, com execução hospedada pendente de um envio normal do trabalho pelo proprietário.
