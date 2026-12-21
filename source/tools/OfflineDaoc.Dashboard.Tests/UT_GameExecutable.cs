using NUnit.Framework;
using OfflineDaoc.Launcher;

namespace DOL.GS.Tests;

/// <summary>Owner 2026-12-21: the client copy is daoccrown.exe; the old game.exe and game.dll still count as the game.</summary>
[TestFixture]
public sealed class UT_GameExecutable
{
    [TestCase(@"C:\Giochi\client\app\daoccrown.exe")]
    [TestCase("DAOCCROWN.EXE")]
    [TestCase("game.exe")]
    [TestCase("game.dll")]
    public void TheClientCopiesAreTheGame(string path) => Assert.That(GameExecutable.IsGameFile(path), Is.True);

    [TestCase("connect.exe")]
    [TestCase("camelot.exe")]
    [TestCase("daoccrown.dll")]
    [TestCase("")]
    [TestCase(null)]
    public void OtherProgramsAreNot(string? path) => Assert.That(GameExecutable.IsGameFile(path), Is.False);

    [Test]
    public void TheCopyIsNamedDaocCrown()
    {
        Assert.That(GameExecutable.FileName, Is.EqualTo("daoccrown.exe"));
        Assert.That(GameExecutable.ProcessNames, Is.EquivalentTo(new[] { "daoccrown", "game" }));
    }
}
