namespace Samaat.Mobile.Runtime;

/// <summary>
/// The sentences that differ between phones, because what an app may do there differs. The views show them as they are;
/// each phone's app picks its set through <see cref="IMobilePlatform.Words"/>.
/// </summary>
/// <param name="NoEarbuds">The empty list, and what to do about it.</param>
/// <param name="NoBattery">The earbuds have no level Samaat can read.</param>
/// <param name="NoNoiseControl">Samaat has no way to their noise control.</param>
/// <param name="NotificationsOff">Alerts are on in Samaat and off in the phone.</param>
/// <param name="ComputerFound">Under a computer that can be paired with.</param>
/// <param name="Moving">On the Computer page: how a move works from here.</param>
public sealed record PhoneWording(
    string NoEarbuds, string NoBattery, string NoNoiseControl, string NotificationsOff, string ComputerFound, string Moving)
{
    public static PhoneWording Android { get; } = new(
        NoEarbuds: "No earbuds are paired with this phone. Pair them in Bluetooth settings, then come back.",
        NoBattery: "This device reports no battery level",
        NoNoiseControl: "Samaat can't control noise cancelling on this device yet. That needs support for this model's own protocol.",
        NotificationsOff: "Notifications are off for Samaat in Android settings",
        ComputerFound: "Ready to pair",
        Moving: "Open an earbuds page to move them between this phone and the computer. Either side can start the move.");

    public static PhoneWording IPhone { get; } = new(
        NoEarbuds: "Connect your earbuds to this iPhone while Samaat is open, and they show up here. Apple only tells apps about earbuds in use.",
        NoBattery: "Apple doesn't let apps read this level, and these earbuds don't send it to Samaat. The iPhone's Batteries widget may show it.",
        NoNoiseControl: "Samaat can't reach noise control on these earbuds from an iPhone. Apple lets apps use only Bluetooth Low Energy, and Samaat found no noise control it knows there.",
        NotificationsOff: "Notifications are off for Samaat in the iPhone's settings",
        ComputerFound: "Samaat is running there",
        Moving: "Open an earbuds page to move them. Keep Samaat open on this iPhone while they move: Apple pauses apps you leave, and only you can connect or disconnect earbuds here, so Samaat asks for a tap.");
}
