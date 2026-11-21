#if UNITY_EDITOR
using NUnit.Framework;
using RTS.Chat;

namespace RTS.Tests
{
    /// <summary>Oyuncu sohbeti küfür / hakaret filtresi (ChatProfanityFilter) için EditMode testleri.</summary>
    [TestFixture]
    public class ChatProfanityFilterTests
    {
        [TestCase("amk")]
        [TestCase("AMK ya")]
        [TestCase("siktir git")]
        [TestCase("hassiktir")]
        [TestCase("ananı sikeyim")]
        [TestCase("anani sikeyim")]
        [TestCase("orospu çocuğu")]
        [TestCase("orospu cocugu")]
        [TestCase("amına koyayım")]
        [TestCase("amina koyayim")]
        [TestCase("şerefsiz herif")]
        [TestCase("serefsiz")]
        [TestCase("sen tam bir gerizekalısın")]
        [TestCase("salak mısın")]
        [TestCase("piç")]
        [TestCase("göt")]
        [TestCase("yarrak")]
        [TestCase("pezevenk")]
        [TestCase("it oğlu it")]
        public void Blocks_TurkishProfanityAndInsults(string text)
        {
            Assert.IsTrue(ChatProfanityFilter.ContainsProfanity(text), text);
        }

        [TestCase("fuck you")]
        [TestCase("FUCK")]
        [TestCase("motherfucker")]
        [TestCase("what the fuck")]
        [TestCase("you piece of shit")]
        [TestCase("bullshit")]
        [TestCase("son of a bitch")]
        [TestCase("asshole")]
        [TestCase("you idiot")]
        [TestCase("dumbass")]
        [TestCase("kill yourself")]
        [TestCase("stfu")]
        public void Blocks_EnglishProfanityAndInsults(string text)
        {
            Assert.IsTrue(ChatProfanityFilter.ContainsProfanity(text), text);
        }

        [TestCase("f u c k")]
        [TestCase("f.u.c.k")]
        [TestCase("f*ck")]
        [TestCase("fuuuuuck")]
        [TestCase("fu ck you")]
        [TestCase("sh1t")]
        [TestCase("b!tch")]
        [TestCase("a$$")]
        [TestCase("a m k")]
        [TestCase("a.m.k")]
        [TestCase("s1kt1r")]
        [TestCase("siiiiiktir")]
        [TestCase("4mk")]
        [TestCase("or ospu")]
        [TestCase("fu​ck")]
        public void Blocks_CommonObfuscations(string text)
        {
            Assert.IsTrue(ChatProfanityFilter.ContainsProfanity(text), text);
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("gg wp")]
        [TestCase("I am attacking from the north")]
        [TestCase("I got it, thanks")]
        [TestCase("send me a pic of your base")]
        [TestCase("class, pass, assassin, assets")]
        [TestCase("cocktail Scunthorpe Dickens")]
        [TestCase("this hit hard")]
        [TestCase("sık sık saldırıyorlar")]
        [TestCase("amin, iyi oyundu")]
        [TestCase("ama ben hazır değilim")]
        [TestCase("askerleri götürün")]
        [TestCase("çok sıkıcı bir maç")]
        [TestCase("cok sikici bir mac")]
        [TestCase("birimler sıkıştı")]
        [TestCase("birimler sikisti")]
        [TestCase("sikke topladım")]
        [TestCase("shiitake mushrooms")]
        [TestCase("ışık yok, sisin altındayız")]
        [TestCase("100 altın ver, 2v2 oynayalım")]
        [TestCase("a b c")]
        public void Allows_CleanMessages(string text)
        {
            Assert.IsFalse(ChatProfanityFilter.ContainsProfanity(text), text);
        }
    }
}
#endif
