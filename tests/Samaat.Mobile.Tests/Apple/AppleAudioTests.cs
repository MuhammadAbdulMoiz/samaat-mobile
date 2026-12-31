using Samaat.Core.Commands;
using Samaat.Handoff.Moving;
using Samaat.Handoff.Protocol;
using Samaat.Platform.Apple;

namespace Samaat.Mobile.Tests.Apple;

public sealed class AppleAudioTests : IDisposable
{
    private const string Address = "AA:BB:CC:DD:EE:01";
    private static readonly RouteOutput Paradox = new(Address + "-tacl", "ParadoX-E");
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(80);
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(10);

    private readonly FakeRoute _route = new();
    private readonly FakeRadio _radio = new();
    private readonly FakePrompt _prompt = new();
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"samaat-earbuds-{Guid.NewGuid():N}.json");

    private AppleAudioLink Link(KnownEarbuds? known = null) => new(_route, _radio, _prompt, known ?? new KnownEarbuds(null));

    [Theory]
    [InlineData("AA:BB:CC:DD:EE:01-tacl", Address)]
    [InlineData("aa:bb:cc:dd:ee:01-tsco", Address)]
    [InlineData("AA-BB-CC-DD-EE-01", Address)]
    [InlineData("Speaker", null)]
    [InlineData("AA:BB:CC:DD:EE", null)]
    [InlineData("AA:BB:CC:DD:EE:019", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TheAddress_ComesOnlyFromAUidThatIsOne(string? uid, string? address) => Assert.Equal(address, RouteAddress.Parse(uid));

    [Fact]
    public void EarbudsInUse_AreListed_AndStayOnceTheyDisconnect()
    {
        using var link = Link();
        Assert.Empty(link.Devices);

        _route.Play(Paradox);
        Assert.Equal([new PhoneAudioDevice(Address, "ParadoX-E", true)], link.Devices);

        _route.Play();
        Assert.Equal([new PhoneAudioDevice(Address, "ParadoX-E", false)], link.Devices);
    }

    [Fact]
    public void EarbudsSeenBefore_SurviveARestart()
    {
        using (Link(new KnownEarbuds(_file)))
        {
            _route.Play(Paradox);
        }

        _route.Play();
        using var again = Link(new KnownEarbuds(_file));

        Assert.Equal("ParadoX-E", Assert.Single(again.Devices).Name);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[{\"Id\":null}]")]
    [InlineData("null")]
    public void ABrokenList_StartsEmpty(string content)
    {
        File.WriteAllText(_file, content);

        Assert.Empty(new KnownEarbuds(_file).All);
    }

    [Fact]
    public void TheList_KeepsTheTwentyUsedLast()
    {
        var known = new KnownEarbuds(null);
        for (var i = 0; i < 25; i++)
        {
            known.Saw(new KnownEarbud($"id{i}", $"Buds {i}", null, DateTimeOffset.UnixEpoch.AddDays(i)));
        }

        Assert.Equal(KnownEarbuds.Max, known.All.Count);
        Assert.Equal("Buds 24", known.All[0].Name);
    }

    [Fact]
    public void AnOutputWithoutAnAddress_ShowsButCantBeMoved()
    {
        _route.Play(new RouteOutput("opaque", "Mystery buds"));
        using var link = Link();

        Assert.True(Assert.Single(link.Earbuds).Connected);
        Assert.Empty(link.Devices);
    }

    [Fact]
    public async Task Connecting_AsksThePerson_AndIsConfirmedByTheOutput()
    {
        _route.Play(Paradox);
        using var link = Link();
        _route.Play();
        _prompt.Person = () => Task.Run(() => _route.Play(Paradox));

        var result = await link.ConnectAsync("AABBCCDDEE01", Long, CancellationToken.None);

        Assert.Equal(CommandStatus.Confirmed, result.Status);
        Assert.Equal(["connect ParadoX-E"], _prompt.Asked);
        Assert.False(_prompt.IsShown);
    }

    [Fact]
    public async Task APersonWhoDoesNothing_IsNotCalledASuccess()
    {
        _route.Play(Paradox);
        using var link = Link();

        var result = await link.DisconnectAsync(Address, Short, CancellationToken.None);

        Assert.Equal(CommandStatus.Rejected, result.Status);
        Assert.Contains("still connected", result.UserMessage, StringComparison.Ordinal);
        Assert.False(_prompt.IsShown);
    }

    [Fact]
    public async Task ACancelledRequest_LeavesTheScreen()
    {
        _route.Play(Paradox);
        using var link = Link();
        using var cts = new CancellationTokenSource(Short);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => link.DisconnectAsync(Address, Long, cts.Token));

        Assert.False(_prompt.IsShown);
    }

    [Fact]
    public async Task ASecondRequest_IsRefusedWhileOneIsOnScreen()
    {
        _route.Play(Paradox);
        using var link = Link();
        var first = link.DisconnectAsync(Address, Long, CancellationToken.None);

        var second = await link.DisconnectAsync(Address, Long, CancellationToken.None);

        Assert.Equal(CommandStatus.Rejected, second.Status);
        Assert.Single(_prompt.Asked);
        _route.Play();
        Assert.Equal(CommandStatus.Confirmed, (await first).Status);
    }

    [Fact]
    public async Task NothingIsAsked_WhenThereIsNothingToDo_OrBluetoothIsOff()
    {
        _route.Play(Paradox);
        using var link = Link();

        Assert.Equal(CommandStatus.Confirmed, (await link.ConnectAsync(Address, Long, CancellationToken.None)).Status);
        Assert.Equal(CommandStatus.Rejected, (await link.ConnectAsync("AABBCCDDEEFF", Long, CancellationToken.None)).Status);
        _radio.Set(on: false);
        Assert.Equal(CommandStatus.Rejected, (await link.DisconnectAsync(Address, Long, CancellationToken.None)).Status);

        Assert.Empty(_prompt.Asked);
    }

    [Fact]
    public async Task TheComputersRequest_ReachesThePersonThroughTheAgent()
    {
        _route.Play(Paradox);
        using var link = Link();
        _route.Play();
        _prompt.Person = () => Task.Run(() => _route.Play(Paradox));

        var reply = await new PhoneAgent(link).HandleAsync(new ConnectAudioMessage(MessageCodec.NormalizeAddress(Address)), CancellationToken.None);

        Assert.Equal(CommandStatus.Confirmed, reply!.Status);
    }

    public void Dispose() => File.Delete(_file);
}
