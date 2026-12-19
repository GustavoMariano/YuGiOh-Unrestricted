# YuGiOh-Unrestricted

[English](README.md) | [Português](README.pt-BR.md)

**YuGiOh-Unrestricted** is a personal learning project that simulates a multiplayer **Yu-Gi-Oh!** card game using .NET 10 web technologies.
The project is driven by nostalgia for the classic Yu-Gi-Oh! TCG and a desire to learn multiplayer game development.  
It provides an interactive platform for friendly duels and showcases real-time gameplay features built with Blazor Server, SignalR, and EF Core in a fun, nostalgic context.

The **“Unrestricted”** name highlights the freedom given to players: instead of enforcing a single official banlist or format, the system lets players define their own rules.  
They can decide which generations of cards, custom restrictions, or house rules to apply, coordinating these agreements through any external communication channel of their choice.

---

## Features

- **Deck Builder** – Build and customize your own decks through a user-friendly web interface. Create the perfect deck from a vast card pool and save it for your next duel.  
- **Real-Time Duels** – Challenge other players in live duels with real-time gameplay. Game state is synchronized instantly between players using SignalR, making each duel feel responsive and authentic.  
- **Card Import** – Upload `NewCards.json` at `/import-cards` to store card data in SQLite. The browser loads card artwork from the image URLs in that file.
- **Online Lobby** – A simple lobby system to select decks and start duels. Players use this interface only to prepare for matches (no built-in chat or communication).  

---

## Technologies Used

- **.NET 10 LTS** – ASP.NET Core 10 and C#. Development uses SDK 10.0.405 or a newer patch in the same feature band.
- **Blazor Server** – Browser UI built with C# and Razor using server-side circuits.
- **SignalR** – Real-time communication library for handling live duel interactions (sends game updates instantly to all players, enabling synchronized gameplay).  
- **EF Core 10.0.16 and SQLite** – Store the catalogue, local accounts, decks and lobby records. SignalR uses the ASP.NET Core shared framework on the server and the 10.0.16 .NET client package in Battle.

## Local development

Install the [.NET 10 SDK 10.0.405](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), which includes the .NET and ASP.NET Core 10.0.16 runtimes. A host running only the compiled app needs a serviced ASP.NET Core 10 runtime. Players need a modern browser.

Run these PowerShell commands from the solution directory to provision a **new** database. Choose a different absolute path if `game.local.db` already exists.

```powershell
dotnet restore YuGiOh-Unrestricted.sln
dotnet tool restore
dotnet build YuGiOh-Unrestricted.sln --no-restore
$localDatabase = Join-Path $PWD 'YuGiOh-Unrestricted/game.local.db'
if (Test-Path -LiteralPath $localDatabase) { throw 'Choose a new database path.' }
$env:ConnectionStrings__Default = "Data Source=$localDatabase"
dotnet ef database update --project YuGiOh-Unrestricted.Infrastructure --startup-project YuGiOh-Unrestricted --no-build --connection $env:ConnectionStrings__Default
dotnet run --project YuGiOh-Unrestricted --launch-profile http --no-build
```

Open [the local site](http://localhost:5294). From Bash, set `export ConnectionStrings__Default="Data Source=$PWD/YuGiOh-Unrestricted/game.local.db"` and use the same `dotnet` commands with `"$ConnectionStrings__Default"` as the connection argument. At startup, the server verifies the migration history and required tables and columns. It reports the database path if verification fails. Apply migrations explicitly before starting. The catalogue starts empty. Keep local databases and backups out of Git. Previously tracked databases can still be present in Git history.

Run `dotnet test --solution YuGiOh-Unrestricted.sln` from the root with `--configuration Debug` or `--configuration Release`. The current baseline is **134 passing tests in Debug and 134 in Release**.

Use temporary SQLite databases for tests and benchmarks. The application's `YuGiOh-Unrestricted/game.db` contains three users and 321 cards and is reserved for normal application use. The xUnit suite uses an isolated ASP.NET Core test host. Account/session protections and multiplayer integrity require further work before public deployment. See the [Task 01 report](docs/tarefa-01-modernizacao.md).

## Account credentials

New nicknames and passwords require at least three Unicode characters. Letters, numbers and symbols work on their own or in any combination. New nicknames have a 32 UTF-16 unit limit and exclude control characters and leading or trailing whitespace. Passwords support up to 128 Unicode characters, including spaces. Existing nicknames still sign in by exact match.

---

## Inspiration

One of the biggest motivations for creating this project came from my weekend duels at my brother’s house.  
To celebrate that, here’s a fun AI-generated artwork of us:  

<p align="center">
  <img src="YuGiOh-Unrestricted/wwwroot/img/family-duel.jpg" alt="Family Duel Inspiration" width="700"/>
</p>

<p align="center">
  <sub>Me as Kaiba | My brother’s wife as Mai Valentine | My brother as Yugi</sub><br>
  <sub>*Image generated using AI*</sub>
</p>

---

## Disclaimer

This is a **fan-made project** created for educational purposes and personal enjoyment.  
It is **not affiliated with or endorsed by Konami** or the official Yu-Gi-Oh! franchise in any way.  
All Yu-Gi-Oh! characters, cards, and names are trademarks of their respective owners.  

---

## Author

Developed by **Gustavo Mariano**  
[GitHub](https://github.com/GustavoMariano) | [LinkedIn](https://www.linkedin.com/in/gustavo-mariano)

---

<div align="center">

*Trust in the Heart of the Cards.*  
*It’s time to duel!*  

</div>
