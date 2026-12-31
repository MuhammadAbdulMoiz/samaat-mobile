using Samaat.UI.Help;

namespace Samaat.Mobile.Runtime;

/// <summary>
/// The sentences that differ between phones, because what an app may do there differs. The views show them as they are;
/// each phone's app picks its set through <see cref="IMobilePlatform.Words"/>.
/// </summary>
/// <param name="NoEarbuds">The heading of the empty list.</param>
/// <param name="EarbudSteps">The three steps under it that bring earbuds here.</param>
/// <param name="OpenSettings">The button under those steps.</param>
/// <param name="TurnOnBluetooth">The button beside "Bluetooth is off".</param>
/// <param name="NoBattery">The earbuds have no level Samaat can read.</param>
/// <param name="NoNoiseControl">Samaat has no way to their noise control.</param>
/// <param name="DisconnectYourself">In the sheet behind "Connected", where the phone lets no app end the link: who can, and where.</param>
/// <param name="DisconnectThere">The button that opens that place, or null when an app can't open it.</param>
/// <param name="NotificationsOff">Alerts are on in Samaat and off in the phone.</param>
/// <param name="ComputerNear">What the phone and the computer need to find each other.</param>
/// <param name="ComputerFound">Under a computer that can be paired with.</param>
/// <param name="MovingIsFor">On the Computer page before pairing: what pairing is good for.</param>
/// <param name="Moving">On the Computer page: how a move works from here.</param>
/// <param name="Help">Whose answers the help page shows.</param>
public sealed record PhoneWording(
    string NoEarbuds, IReadOnlyList<GuideStep> EarbudSteps, string OpenSettings, string TurnOnBluetooth, string NoBattery, string NoNoiseControl,
    string DisconnectYourself, string? DisconnectThere, string NotificationsOff, string ComputerNear, string ComputerFound, string MovingIsFor, string Moving, HelpFor Help)
{
    public static PhoneWording Android { get; } = new(
        NoEarbuds: "No earbuds paired yet",
        EarbudSteps:
        [
            new("1", "Open the earbuds' case next to this phone", "Most need their button held until a light blinks"),
            new("2", "Pair them in Bluetooth settings", "Tap Pair new device and pick them"),
            new("3", "Come back to Samaat", "They show up here with their battery and controls"),
        ],
        OpenSettings: "Bluetooth settings",
        TurnOnBluetooth: "Turn on",
        NoBattery: "This device reports no battery level",
        NoNoiseControl: "Samaat can't control noise cancelling on this device yet. That needs support for this model's own protocol.",
        DisconnectYourself: "Android leaves this to you: choose your earbuds in Bluetooth settings, then Disconnect. They stay paired, so you can connect again any time.",
        DisconnectThere: "Open Bluetooth settings",
        NotificationsOff: "Notifications are off for Samaat in Android settings",
        ComputerNear: "Both on the same Wi-Fi, or paired in Bluetooth settings",
        ComputerFound: "Ready to pair",
        MovingIsFor: "Move your earbuds between the two in one tap",
        Moving: "Open an earbuds page to move them between this phone and the computer. Either side can start the move.",
        Help: HelpFor.Phone);

    public static PhoneWording IPhone { get; } = new(
        NoEarbuds: "No earbuds in use yet",
        EarbudSteps:
        [
            new("1", "Pair them with this iPhone", "In Settings, under Bluetooth. Skip this if you already have"),
            new("2", "Connect them while Samaat is open", "Apple only tells apps about earbuds in use"),
            new("3", "Find them here", "With battery and controls, where the earbuds share them over Bluetooth Low Energy"),
        ],
        OpenSettings: "Open Settings",
        TurnOnBluetooth: "Open Settings",
        NoBattery: "Apple doesn't let apps read this level, and these earbuds don't send it to Samaat. The iPhone's Batteries widget may show it.",
        NoNoiseControl: "Samaat can't reach noise control on these earbuds from an iPhone. Apple lets apps use only Bluetooth Low Energy, and Samaat found no noise control it knows there.",
        DisconnectYourself: "Apple leaves this to you: open Control Centre, touch and hold the Bluetooth button and tap your earbuds. They stay paired, so you can connect again any time.",
        DisconnectThere: null,
        NotificationsOff: "Notifications are off for Samaat in the iPhone's settings",
        ComputerNear: "Both on the same Wi-Fi",
        ComputerFound: "Samaat is running there",
        MovingIsFor: "Move your earbuds between the two without pairing them again",
        Moving: "Open an earbuds page to move them. Keep Samaat open on this iPhone while they move: Apple pauses apps you leave, and only you can connect or disconnect earbuds here, so Samaat asks for a tap.",
        Help: HelpFor.IPhone);
}

/// <summary>One numbered step of an empty page.</summary>
public sealed record GuideStep(string Number, string Title, string Detail);
