using NUnit.Framework;

namespace Celestine.Tests;

public class InputBlockTests
{
    [Test] public void Card_BlocksMouseOnly()
    {
        InputBlock.Card = true;
        try
        {
            Assert.That(InputBlock.BlocksMouse, Is.True);
            Assert.That(InputBlock.BlocksKeys, Is.False, "a card under a parked pointer must not eat the player's keys");
        }
        finally { InputBlock.Card = false; }
    }
}
