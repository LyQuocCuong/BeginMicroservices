namespace ShopFlow.Checkout;

/// <summary>Is this a card number at all? We ask that before we bother the bank.</summary>
public static class CardCheck
{
    public static bool Current(string card) => card.Length is >= 12 and <= 19 && card.All(char.IsAsciiDigit);

    /// <summary>
    /// The new one also finds typing errors: the last digit of a card number is a checksum (Luhn).
    /// It went through code review and all tests. Do you see what is wrong with it?
    /// </summary>
    public static bool New(string card) => card.Length == 16 && card.All(char.IsAsciiDigit) && HasValidChecksum(card);

    private static bool HasValidChecksum(string card)
    {
        var sum = 0;
        for (var i = 0; i < card.Length; i++)
        {
            var digit = card[^(i + 1)] - '0';
            if (i % 2 == 1) digit = digit > 4 ? digit * 2 - 9 : digit * 2;
            sum += digit;
        }
        return sum % 10 == 0;
    }
}
