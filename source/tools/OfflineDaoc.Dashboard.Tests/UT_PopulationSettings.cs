using System;
using System.IO;
using NUnit.Framework;
using OfflineDaoc.Dashboard.Desktop;
using OfflineDaoc.Launcher;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_PopulationSettings
{
    private static string TempDatabase() =>
        Path.Combine(Path.GetTempPath(), "population-settings-" + Guid.NewGuid().ToString("N") + ".db");

    [Test]
    public void DefaultsAreTheAgreedValues()
    {
        var settings = new PopulationSettings();
        Assert.Multiple(() =>
        {
            Assert.That(settings.Enabled, Is.True);
            Assert.That(settings.TargetPerRealm, Is.EqualTo(40));
            Assert.That(settings.Cap36To49, Is.EqualTo(80));
            Assert.That(settings.Cap50, Is.EqualTo(302));
            Assert.That(settings.TotalCap, Is.EqualTo(50_000));
            Assert.That(settings.CreationMinutes, Is.EqualTo(30));
            Assert.That(settings.CreationBatch, Is.EqualTo(8));
            Assert.That(settings.CapMinutes, Is.EqualTo(5));
            Assert.That(settings.MaxParkedPerBand, Is.EqualTo(50));
        });
    }

    [Test]
    public void RoundTripUsesTheLocalOptionsTable()
    {
        string path = TempDatabase();
        try
        {
            var saved = new PopulationSettings
            {
                Enabled = false,
                TargetPerRealm = 25,
                Cap36To49 = 60,
                Cap50 = 250,
                TotalCap = 1234,
                CreationMinutes = 15,
                CreationBatch = 4,
                CapMinutes = 3,
            };
            saved.Save(path, () => true);
            PopulationSettings loaded = PopulationSettings.Load(path);
            Assert.Multiple(() =>
            {
                Assert.That(loaded.Enabled, Is.False);
                Assert.That(loaded.TargetPerRealm, Is.EqualTo(25));
                Assert.That(loaded.Cap36To49, Is.EqualTo(60));
                Assert.That(loaded.Cap50, Is.EqualTo(250));
                Assert.That(loaded.TotalCap, Is.EqualTo(1234));
                Assert.That(loaded.CreationMinutes, Is.EqualTo(15));
                Assert.That(loaded.CreationBatch, Is.EqualTo(4));
                Assert.That(loaded.CapMinutes, Is.EqualTo(3));
            });
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void SaveRequiresTheServerStoppedBeforeAndDuringTheWrite()
    {
        string path = TempDatabase();
        try
        {
            Assert.Throws<InvalidOperationException>(() => new PopulationSettings().Save(path, () => false));
            int calls = 0;
            Assert.Throws<InvalidOperationException>(() =>
                new PopulationSettings { TargetPerRealm = 33 }.Save(path, () => ++calls == 1));
            Assert.That(PopulationSettings.Load(path).TargetPerRealm, Is.EqualTo(40));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void ValuesAreClampedToTheirRanges()
    {
        PopulationSettings settings = new PopulationSettings
        {
            TargetPerRealm = -1,
            Cap36To49 = 20_000,
            Cap50 = -5,
            TotalCap = 2_000_000,
            CreationMinutes = 0,
            CreationBatch = 81,
            CapMinutes = 0,
        }.Clamped();
        Assert.Multiple(() =>
        {
            Assert.That(settings.TargetPerRealm, Is.EqualTo(0));
            Assert.That(settings.Cap36To49, Is.EqualTo(10_000));
            Assert.That(settings.Cap50, Is.EqualTo(0));
            Assert.That(settings.TotalCap, Is.EqualTo(1_000_000));
            Assert.That(settings.CreationMinutes, Is.EqualTo(1));
            Assert.That(settings.CreationBatch, Is.EqualTo(80));
            Assert.That(settings.CapMinutes, Is.EqualTo(1));
        });
    }

    [Test]
    public void NextCreationHonorsDeficitBatchAndTotalCap()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PopulationPlan.NextCreation(0, 40, 8, 1_641, 50_000), Is.EqualTo(8));
            Assert.That(PopulationPlan.NextCreation(39, 40, 8, 1_641, 50_000), Is.EqualTo(1));
            Assert.That(PopulationPlan.NextCreation(40, 40, 8, 1_641, 50_000), Is.EqualTo(0));
            Assert.That(PopulationPlan.NextCreation(0, 40, 8, 49_999, 50_000), Is.EqualTo(1));
            Assert.That(PopulationPlan.NextCreation(0, 40, 8, 50_000, 50_000), Is.EqualTo(0));
            Assert.That(PopulationPlan.NextCreation(0, 40, 8, 900_000, 0), Is.EqualTo(8));
        });
    }

    [Test]
    public void StealthBotsDoNotFillTheNormalTarget()
    {
        (int normal, int stealth) = PopulationPlan.SplitBand(new[]
        {
            (ClassId: 1, Count: 39),
            (ClassId: 3, Count: 2),
        });

        Assert.Multiple(() =>
        {
            Assert.That(normal, Is.EqualTo(39));
            Assert.That(stealth, Is.EqualTo(2));
            Assert.That(PopulationPlan.NextCreation(normal, 40, 8, 1_700, 50_000), Is.EqualTo(1));
        });
    }
}
