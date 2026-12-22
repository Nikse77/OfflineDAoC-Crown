using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS;

/// <summary>
/// Owner 2026-12-22: which pending dashboard commands one poll starts, and where. Resumes run on the population timer
/// thread, deletions and parkings on the game loop at most <see cref="MaximumHeavyPerPass"/> at a time, the other
/// kinds on the game loop at once. A bot's commands run one at a time, in the order they were asked for.
/// </summary>
public static class AutonomousOwnerCommandPlan
{
    /// <summary>A deletion took about 30 ms on 2026-12-21; the command poll runs every 3 seconds.</summary>
    public const int MaximumHeavyPerPass = 4;

    public readonly record struct Command(long CommandId, long BotId, string Type)
    {
        public Running AsRunning() => new(BotId, IsHeavy(Type));
    }

    /// <summary>A command started by an earlier poll and not finished yet.</summary>
    public readonly record struct Running(long BotId, bool Heavy);

    public static bool IsBackground(string type) =>
        string.Equals(type, AutonomousPopulationController.ResumeCommandType, StringComparison.OrdinalIgnoreCase);

    public static bool IsHeavy(string type) =>
        string.Equals(type, "Delete", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(type, AutonomousPopulationController.ParkCommandType, StringComparison.OrdinalIgnoreCase);

    public static (IReadOnlyList<Command> Background, IReadOnlyList<Command> GameLoop) Next(
        IEnumerable<Command> pending, IReadOnlyCollection<Running> running)
    {
        var background = new List<Command>();
        var gameLoop = new List<Command>();
        HashSet<long> busy = running.Select(command => command.BotId).ToHashSet();
        int heavy = running.Count(command => command.Heavy);
        foreach (Command command in pending.OrderBy(command => command.CommandId))
        {
            // Also marks the bot of a command left for later, so that its next command cannot overtake it.
            if (!busy.Add(command.BotId))
                continue;
            if (IsBackground(command.Type))
                background.Add(command);
            else if (!IsHeavy(command.Type))
                gameLoop.Add(command);
            else if (heavy < MaximumHeavyPerPass)
            {
                heavy++;
                gameLoop.Add(command);
            }
        }
        return (background, gameLoop);
    }
}
