namespace IranVPN.Core.Domain;

/// <summary>Decorative motion only; tunnel state remains the authoritative source.</summary>
public static class UiMotionPolicy
{
    public const int NavigationMs = 150;
    public const int StateMs = 160;
    public static bool Enabled(bool reducedMotion, bool matteLowPower, bool systemAnimationsAllowed) => !reducedMotion && !matteLowPower && systemAnimationsAllowed;
}
