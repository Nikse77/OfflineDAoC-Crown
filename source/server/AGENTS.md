# AGENTS.md - Guidance for AI Agents

> ## ⚠️ ABSOLUTE RULE — AUTHORIZATION BEFORE EVERY CHANGE (owner 2026-11-25)
>
> **Before changing anything** — code, tests, documents, configuration, database, memory, commits, builds, installation,
> server start/stop, push — **always ask the owner for explicit authorization**, explaining briefly what you want to change,
> what changes and why, and what risks there are. Without an **explicit "sì"** make **no** change, not even one line.
> This rule applies to **every session** and must be **read again after every compaction**: it is never optional.
> **Exceptions (owner 2026-11-25):**
> 1. **During an "installa" already authorized:** a compile/build error that stops the build is fixed minimally and the work
> resumes; a test that needs adjusting (old expectation, count, setup) is adjusted and the work resumes, without asking. If the
> test shows that the work done is wrong or breaks the requested behaviour, stop and discuss it.
> 2. **Outside the installation:** writing or adjusting tests needs no authorization; if a test invalidates the work done, stop
> and discuss it. Never weaken a test to hide a defect. Running the tests stays subject to the build / stopped-server rules.
> 3. Every other change outside the installation needs the "sì".
> 4. **Commit (owner 2026-11-25):** a commit is always part of the agreed change and is made **at the end of the change**,
> without asking for a separate permission. Changes that were not agreed are never committed.
> **Build/tests and "installa".** Do not run `dotnet build` or `dotnet test` on the server for a commit-only request:
> building and testing are part of "installa", with the server stopped. A commit authorizes only the commit.
> The full rule is at the top of the main [AGENTS.md](../../AGENTS.md).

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
