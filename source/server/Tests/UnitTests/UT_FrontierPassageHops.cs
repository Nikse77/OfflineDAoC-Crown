using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Owner 2026-11-17: a change of frontier is always one passage. In a foreign frontier the realm's medallion merchant sells the
    /// home medallion and the one of the third frontier (the stock is chosen by realm and region), so nobody goes home first.
    /// </summary>
    [TestFixture]
    public class UT_FrontierPassageHops
    {
        [TestCase(eRealm.Albion, 100, "OFMerchant_Alb_HomeMid")] [TestCase(eRealm.Albion, 200, "OFMerchant_Alb_HomeHib")]
        [TestCase(eRealm.Midgard, 1, "OFMerchant_Mid_HomeAlb")] [TestCase(eRealm.Midgard, 200, "OFMerchant_Mid_HomeHib")]
        [TestCase(eRealm.Hibernia, 1, "OFMerchant_Hib_HomeAlb")] [TestCase(eRealm.Hibernia, 100, "OFMerchant_Hib_HomeMid")]
        public void EachForeignFrontierHasItsOwnMedallionStockForTheThirdFrontier(eRealm realm, int region, string stock) =>
            Assert.That(FrontierSupplyMerchantPolicy.MedallionStock(realm, (ushort)region), Is.EqualTo(stock));

        [TestCase(eRealm.Albion, 100, "home_necklace", "emain_necklace")]
        [TestCase(eRealm.Albion, 200, "home_necklace", "odin_necklace")]
        [TestCase(eRealm.Midgard, 1, "home_necklace", "emain_necklace")]
        [TestCase(eRealm.Midgard, 200, "home_necklace", "hadrian_necklace")]
        [TestCase(eRealm.Hibernia, 1, "home_necklace", "odin_necklace")]
        [TestCase(eRealm.Hibernia, 100, "home_necklace", "hadrian_necklace")]
        public void TheDestinationsOfAForeignFrontierAreTheHomeAndTheThirdFrontier(eRealm realm, int region, string home, string third)
        {
            var homePassage = AutonomousFrontierTransport.Destination(realm, (ushort)(realm switch
            {
                eRealm.Albion => 1, eRealm.Midgard => 100, _ => 200,
            }));
            Assert.That(homePassage.Medallion, Is.EqualTo(home));
            ushort thirdRegion = (ushort)(third switch { "emain_necklace" => 200, "odin_necklace" => 100, _ => 1 });
            Assert.That(thirdRegion, Is.Not.EqualTo(region));
            Assert.That(AutonomousFrontierTransport.Destination(realm, thirdRegion).Medallion, Is.EqualTo(third));
        }
    }
}
