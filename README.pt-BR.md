# YuGiOh-Unrestricted

[English](README.md) | [Português](README.pt-BR.md)

**YuGiOh-Unrestricted** é um projeto pessoal de aprendizado que simula um jogo de cartas **Yu-Gi-Oh!** multiplayer utilizando tecnologias .NET 10.
O projeto foi motivado pela nostalgia do clássico Yu-Gi-Oh! TCG e pela vontade de aprender sobre desenvolvimento de jogos multiplayer na web.  
Ele fornece uma plataforma interativa para duelos amigáveis e demonstra recursos de jogo em tempo real construídos com Blazor Server, SignalR e EF Core em um contexto divertido e nostálgico.

O nome **“Unrestricted”** destaca a liberdade dada aos jogadores: em vez de impor uma banlist oficial ou formato único, o sistema permite que os próprios jogadores definam suas regras.  
Eles podem decidir quais gerações de cartas, restrições personalizadas ou regras alternativas aplicar, combinando previamente ou durante o duelo através de qualquer canal de comunicação externa de sua escolha.

---

## Funcionalidades

- **Construtor de Decks** – Crie e personalize seus decks através de uma interface intuitiva. Monte o deck perfeito a partir de uma vasta coleção de cartas e salve-o para o próximo duelo.  
- **Duelos em Tempo Real** – Desafie outros jogadores em duelos online em tempo real. O estado do jogo é sincronizado instantaneamente entre os jogadores usando SignalR, tornando cada duelo responsivo e autêntico.  
- **Importação de Cartas** – Envie `NewCards.json` em `/import-cards` para armazenar os dados das cartas em SQLite. O navegador carrega as imagens a partir dos endereços presentes no arquivo.
- **Lobby Online** – Um sistema simples de lobby para selecionar decks e iniciar duelos. Os jogadores usam essa interface apenas para se preparar para a partida (não há chat embutido).  

---

## Tecnologias Utilizadas

- **.NET 10 LTS** – ASP.NET Core 10 e C#. Em desenvolvimento, use o SDK 10.0.405 ou uma correção mais recente da mesma faixa.
- **Blazor Server** – Interface em navegador construída com C# e Razor e circuitos no servidor.
- **SignalR** – Biblioteca para comunicação em tempo real, responsável por manter a sincronização dos duelos entre os jogadores.  
- **EF Core 10.0.16 e SQLite** – Armazenam catálogo, contas locais, decks e registros do lobby. O SignalR usa o framework compartilhado do ASP.NET Core no servidor e o cliente .NET 10.0.16 em Battle.

---

## Desenvolvimento local

Instale o [SDK .NET 10.0.405](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), que inclui os runtimes .NET e ASP.NET Core 10.0.16. Um host que apenas executa o binário precisa de uma versão atualizada do ASP.NET Core Runtime 10. Para jogar, basta um navegador moderno.

Na pasta da solução, em PowerShell, provisione um banco **novo**. Escolha outro caminho absoluto se `game.local.db` já existir.

```powershell
dotnet restore YuGiOh-Unrestricted.sln
dotnet tool restore
dotnet build YuGiOh-Unrestricted.sln --no-restore
$localDatabase = Join-Path $PWD 'YuGiOh-Unrestricted/game.local.db'
if (Test-Path -LiteralPath $localDatabase) { throw 'Escolha um caminho de banco novo.' }
$env:ConnectionStrings__Default = "Data Source=$localDatabase"
dotnet ef database update --project YuGiOh-Unrestricted.Infrastructure --startup-project YuGiOh-Unrestricted --no-build --connection $env:ConnectionStrings__Default
dotnet run --project YuGiOh-Unrestricted --launch-profile http --no-build
```

Abra a [aplicação local](http://localhost:5294). No Bash, use `export ConnectionStrings__Default="Data Source=$PWD/YuGiOh-Unrestricted/game.local.db"` e os mesmos comandos `dotnet`, com `"$ConnectionStrings__Default"` em `--connection`. Na inicialização, a aplicação verifica o histórico de migrations e a presença das tabelas e colunas necessárias. Em caso de falha, informa o caminho do banco. Aplique as migrations explicitamente antes de iniciar. O catálogo começa vazio. Mantenha bancos e backups fora do Git. Arquivos retirados do rastreamento ainda podem existir no histórico Git.

Execute `dotnet test --solution YuGiOh-Unrestricted.sln` na raiz com `--configuration Debug` ou `--configuration Release`. O baseline atual é de **134 testes aprovados em Debug e 134 em Release**.

Use bancos SQLite temporários para testes e benchmarks. O arquivo `YuGiOh-Unrestricted/game.db` contém três usuários e 321 cartas e é reservado ao uso normal da aplicação. A suíte xUnit usa um host ASP.NET Core de teste isolado. Proteção de contas, sessões e integridade multiplayer requerem trabalho adicional antes de exposição pública. Consulte o [relatório da Tarefa 01](docs/tarefa-01-modernizacao.md).

## Credenciais de conta

Nicknames novos e senhas exigem pelo menos três caracteres Unicode. Letras, números e símbolos podem ser usados sozinhos ou em qualquer combinação. O nickname novo tem limite de 32 unidades UTF-16 e exclui caracteres de controle e espaços nas bordas. Senhas aceitam até 128 caracteres Unicode, incluindo espaços. O login continua reconhecendo nicknames existentes pela grafia exata.

---

## Inspiração

Uma das maiores motivações para criar este projeto veio dos duelos de fim de semana na casa do meu irmão.  
Para celebrar isso, aqui está uma arte divertida gerada por IA representando a gente:  

<p align="center">
  <img src="YuGiOh-Unrestricted/wwwroot/img/family-duel.jpg" alt="Inspiração Família YuGiOh" width="700"/>
</p>

<p align="center">
  <sub>Eu como Kaiba | Esposa do meu irmão como Mai Valentine | Meu irmão como Yugi</sub><br>
  <sub>*Imagem gerada por IA*</sub>
</p>

---

## Aviso Legal

Este é um **projeto feito por fã**, criado apenas para fins educacionais e de diversão pessoal.  
Ele **não possui afiliação nem é endossado pela Konami** ou pela franquia oficial Yu-Gi-Oh!.  
Todos os personagens, cartas e nomes de Yu-Gi-Oh! são marcas registradas de seus respectivos proprietários.  

---

## Autor

Desenvolvido por **Gustavo Mariano**  
[GitHub](https://github.com/GustavoMariano) | [LinkedIn](https://www.linkedin.com/in/gustavo-mariano)

---

<div align="center">

*Confie no Coração das Cartas.*  
*É hora do duelo!*  

</div>
