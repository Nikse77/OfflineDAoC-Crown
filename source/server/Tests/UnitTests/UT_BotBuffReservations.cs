using System;
using System.Linq;
using System.Threading.Tasks;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_BotBuffReservations
    {
        [Test]
        public void SixCastersCannotReserveTheSameBuffOnTheSameTarget()
        {
            var claims = new BotBuffReservations<object>();
            object target = new();
            var won = new bool[6];
            Parallel.For(0, 6, i => won[i] = claims.TryReserve(new(), target, 1, 0, 3000));
            Assert.That(won.Count(value => value), Is.EqualTo(1));
        }

        [Test]
        public void DifferentTargetsAndBuffFamiliesRemainAvailable()
        {
            var claims = new BotBuffReservations<object>();
            object caster = new(), player = new(), pet = new();
            Assert.That(claims.TryReserve(caster, player, 1, 0, 3000), Is.True);
            Assert.That(claims.TryReserve(new(), player, 2, 0, 3000), Is.True);
            Assert.That(claims.TryReserve(new(), pet, 1, 0, 3000), Is.True);
            Assert.That(new BotBuffReservations<object>().TryReserve(new(), player, 1, 0, 3000), Is.True);
        }

        [Test]
        public void FailedAndInterruptedCastsCannotLeavePermanentReservations()
        {
            var claims = new BotBuffReservations<object>();
            object caster = new(), target = new();
            claims.TryReserve(caster, target, 1, 0, 3000);
            claims.Release(new(), target, 1);
            Assert.That(claims.IsReserved(target, 1, 100), Is.True);
            claims.Release(caster, target, 1);
            Assert.That(claims.TryReserve(caster, target, 1, 100, 3000), Is.True);
            Assert.That(claims.IsReserved(target, 1, 5100), Is.False);
            Assert.That(claims.TryReserve(new(), target, 1, 5100, 3000), Is.True);
        }

        [Test]
        public void SelectionCanChooseAnyEligibleMemberIncludingTheLastPet()
        {
            object first = new(), buffed = new(), pet = new();
            object[] pool = [first, buffed, pet];
            Assert.That(BotBuffReservations<object>.Choose(pool, x => x != buffed, _ => 0), Is.SameAs(pet));
            Assert.That(BotBuffReservations<object>.Choose(pool, x => x != buffed, n => n - 1), Is.SameAs(first));
            Assert.That(BotBuffReservations<object>.Choose(pool, _ => false), Is.Null);
        }

        [Test]
        public void GroupRealmBuffClaimsReserveOneCasterPerFamilyAndExpire()
        {
            var claims = new BotGroupBuffClaims();
            object first = new(), second = new();
            Assert.That(claims.TryReserve(first, 7, 0, 3000), Is.True);
            Assert.That(claims.TryReserve(second, 7, 100, 3000), Is.False);
            Assert.That(claims.TryReserve(second, 8, 100, 3000), Is.True);
            claims.Release(second, 7);
            Assert.That(claims.IsReserved(7, 100), Is.True, "another caster cannot release the claim");
            claims.Release(first, 7);
            Assert.That(claims.IsReserved(7, 100), Is.False);
            Assert.That(claims.TryReserve(first, 7, 100, 3000), Is.True);
            Assert.That(claims.IsReserved(7, 5099), Is.True);
            Assert.That(claims.IsReserved(7, 5100), Is.False);
        }
    }
}
