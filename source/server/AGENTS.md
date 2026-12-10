# AGENTS.md - Guidance for AI Agents

> ## ⚠️ REGOLA ASSOLUTA — AUTORIZZAZIONE PRIMA DI OGNI MODIFICA (owner 2026-11-25)
>
> **Prima di modificare qualsiasi cosa** — codice, test, documenti, configurazione, database, memoria, commit, build, installazione,
> avvio/stop del server, push — **chiedere sempre all'owner l'autorizzazione esplicita**, spiegando in sintesi cosa si vuole modificare,
> cosa cambia e perché, e quali rischi ci sono. Senza un **"sì" esplicito** non fare **nessuna** modifica, nemmeno una riga.
> Questa regola vale a **ogni sessione** e va **riletta dopo ogni compattazione**: non è mai opzionale.
> **Eccezioni (owner 2026-11-25):**
> 1. **Durante un "installa" già autorizzato:** un errore di compilazione/build che ferma il build si corregge al minimo e si
> riprende; un test che va adeguato (aspettativa vecchia, conteggio, setup) si adegua e si riprende, senza chiedere. Se il test
> dimostra che il lavoro fatto è sbagliato o invalida il comportamento richiesto, ci si ferma e se ne discute.
> 2. **Fuori dall'installazione:** la scrittura/adeguamento dei test non richiede autorizzazione; se il test invalida il lavoro
> fatto, ci si ferma e se ne discute. Mai indebolire un test per nascondere un difetto. Eseguire i test resta soggetto alle
> regole di build/server fermo.
> 3. Ogni altra modifica fuori dall'installazione richiede il "sì".
> 4. **Commit (owner 2026-11-25):** un commit fa sempre parte della modifica concordata e si fa **alla fine della modifica**,
> senza chiedere un permesso separato. Non si committano mai modifiche non concordate.
> **Build/test e "installa".** Non eseguire `dotnet build` o `dotnet test` sul server per una richiesta di solo commit:
> compilazione e test fanno parte di "installa", con il server fermo. Un commit autorizza solo il commit.
> La regola completa è in cima al [AGENTS.md](../../AGENTS.md) principale.

This file provides guidance for AI coding agents working in the server folder (`source/server`). The project rules (the owner's
gameplay rules, the protection of player data, no push until the owner says so) are in the root [AGENTS.md](../../AGENTS.md):
read it first.

## PvE changes never touch the RvR

The owner's most important rule (2026-11-17): a change made for a PvE situation must NEVER alter the behavior of the bots in RvR.
Before touching a shared path (`AutonomousWorldBotController.SelectCamp`, the group coordinator, `BotBrain`, the policies), find out
who else goes through it (a "dynamic" or "shared" group is not only a PvE group). Gate the PvE rule on the objective, put it in its
own function, leave the RvR branch as it was, and add a test that pins the old RvR result (see `UT_AutonomousGroupTargetPolicy`:
`SelectFixedEightManLevel` is the RvR window, `SelectPveGroupLevel` the PvE one). Full text in the root [AGENTS.md](../../AGENTS.md).

## Project Overview

The server of Offline DAoC Crown: a .NET 10 Dark Age of Camelot server emulator for one player, with autonomous gamebots and
companion bots. It is built on OpenDAoC through the original Offline DAoC project (see [README.md](README.md)).

## Build Commands

> The build and test commands below are run by the install flow on "installa". Do not run them for a commit-only request; a commit authorizes only the commit. `dotnet run` starts the server and is not part of a commit, a build or a test request.

```bash
# Build the solution (Debug)
dotnet build "Dawn of Light.sln"

# Build in Release mode
dotnet build "Dawn of Light.sln" -c Release

# Run the server
dotnet run --project CoreServer

# Run all tests (NUnit)
dotnet test Tests/Tests.csproj

# Run a single test by name
dotnet test Tests/Tests.csproj --filter "FullyQualifiedName~UT_SessionIdAllocator.Allocate_ShouldAllocateUniqueSessionIds_Concurrently"

# Run tests matching a pattern
dotnet test Tests/Tests.csproj --filter "FullyQualifiedName~UT_CharacterStat"

```

## Solution Structure

| Directory | Purpose |
|-----------|---------|
| CoreBase/ | Shared utilities: logging (log4net), networking, threading, MPK file handling |
| CoreDatabase/ | ORM layer with `DataObject` base class, MySQL and SQLite support |
| CoreServer/ | Entry point (`MainClass.cs`) |
| GameServer/ | All game logic (~2300 files). Most development happens here |
| Tests/ | NUnit tests in `UnitTests/` and `IntegrationTests/` |
| Pathing/ | Detour-based pathfinding library |
| GameServer/bots/ | Bot system (GameBot, BotManager, BotBrain, BotCommand, etc.) |
| GameServer/ECS-*/ | Entity-Component-System architecture (Components, Services, Effects) |

## Code Style Guidelines

### Formatting (from .editorconfig)

- **Indentation**: 4 spaces (no tabs)
- **Line endings**: CRLF
- **Namespace style**: Block-scoped (not file-scoped)
- **Braces**: Prefer braces when multiline
- **Expression bodies**: Use for properties, indexers, accessors, lambdas. Avoid for methods, constructors, operators, local functions.

### Naming Conventions

- **Types/Classes**: PascalCase (e.g., `GameBot`, `BotManager`)
- **Interfaces**: Prefix with `I` (e.g., `IGamePlayer`, `ICharacterClass`)
- **Properties/Methods/Events**: PascalCase
- **Private fields**: Can use `_camelCase` or `m_camelCase`

### Import Style

- Place `using` statements outside the namespace declaration
- Prefer simple using statements where appropriate
- Order: System namespaces first, then project namespaces

### Example Class Structure

```csharp
using System;
using System.Collections.Generic;
using DOL.Database;

namespace DOL.GS
{
    public class MyClass : BaseClass
    {
        private readonly ILog log = LogManager.GetLogger(typeof(MyClass));
        
        public string MyProperty { get; private set; }
        
        public void MyMethod()
        {
            // code here
        }
    }
}
```

### Logging

Use log4net for logging:
```csharp
using log4net;

private static readonly ILog log = LogManager.GetLogger(typeof(MyClass));

if (log.IsErrorEnabled)
    log.Error("Error message");
```

### Error Handling

- Wrap service ticks in try-catch blocks
- Log exceptions with appropriate severity
- Use `GameServiceUtils.HandleServiceException` for ECS service errors

### Database Objects

- Inherit from `DataObject`
- Use `[DataTable]` and `[DataElement]` attributes
- Save via `GameServer.Database.SaveObject()` or `AddObject()`

### Command System

- Classes with `[CmdAttribute]` go in `GameServer/commands/`
- Player commands: `playercommands/`
- GM commands: `gmcommands/`
- Admin commands: `admincommands/`

### ECS System

Services use `GameLoop.GetListForTick<T>()` or `ServiceObjectStore` to get entities for processing. Services should:
- Inherit from `GameServiceBase`
- Implement `Tick()` method
- Handle exceptions gracefully

### Bot System

- `GameBot.cs` extends `GameNPC`, implements `IGamePlayer`
- Bot AI in `BotBrain.cs` and subclasses (BotMeleeAI, BotHealerAI, etc.)
- Bot commands handled by `BotCommand.cs`
- Bot data persisted via `BotDatabase.cs`

## Important Patterns

- **Static singletons**: `GameServer.Instance`, `BotManager` methods are static
- **Event system**: Handlers registered via `GameEventMgr`
- **Game loop**: Services tick on `GameLoop` intervals
- **Components**: ECS components attached to game objects (AttackComponent, EffectListComponent, etc.)

## Key Files

- `GameServer/GameServer.cs` - Main game server class
- `GameServer/GamePlayer.cs` - Player character base class
- `GameServer/bots/GameBot.cs` - Bot implementation
- `GameServer/commands/playercommands/PlayerCommand.cs` - Player command handler base

## Testing

- Use NUnit with `[TestFixture]` attribute
- Test methods use `[Test]` attribute
- Use `Assert.That(actual, Is.EqualTo(expected))` style assertions

```csharp
using NUnit.Framework;

[TestFixture]
public class UT_MyTest
{
    [Test]
    public void MyTestMethod()
    {
        Assert.That(result, Is.EqualTo(expected));
    }
}
```

## Common Issues

- Bots must implement `IGamePlayer` interface for full player functionality
- ECS components on GameLiving use lowercase names but expose PascalCase via explicit interface implementation
- Database operations require `GameServer.Database` access
- Thread safety important for concurrent game loop processing
