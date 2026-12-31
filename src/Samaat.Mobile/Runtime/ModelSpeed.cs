using System.Diagnostics;
using Samaat.Core.Diagnostics;
using Samaat.UI.Solids;

namespace Samaat.Mobile.Runtime;

/// <summary>
/// Whether this phone draws the 3D models fast enough to turn them. It's measured once, on the first model somebody looks at:
/// a turn that stutters looks broken and warms the phone, so a slower one keeps the still picture, which looks the same.
/// </summary>
/// <param name="measure">How long one drawing of a model takes; tests give their own.</param>
public sealed class ModelSpeed(Func<SolidPiece, Task<TimeSpan?>>? measure = null)
{
    /// <summary>
    /// The longest one piece may take. Three pieces turn together, so this is about ten drawings a second, at the size a
    /// moving model is drawn with on a slow device (StandingImage draws it more roughly then).
    /// </summary>
    public static readonly TimeSpan Slowest = TimeSpan.FromMilliseconds(34);

    /// <summary>A piece's width on a phone is 300 pixels or so, and a moving one may be drawn with 0.6 of them.</summary>
    private const int Across = 180;

    private readonly Func<SolidPiece, Task<TimeSpan?>> _measure = measure ?? MeasureAsync;
    private readonly SemaphoreSlim _once = new(1, 1);
    private bool? _fast;

    public async Task<bool> IsEnoughAsync(SolidPiece piece)
    {
        await _once.WaitAsync();
        try
        {
            if (_fast is null)
            {
                if (await _measure(piece) is not { } took)
                {
                    return false; // this model can't be drawn at all, which says nothing about the phone
                }

                _fast = took <= Slowest;
                SamaatLog.Info("3D models", $"One piece takes {took.TotalMilliseconds:0} ms on this phone, so they {(_fast == true ? "turn" : "stay still pictures")}");
            }

            return _fast.Value;
        }
        finally
        {
            _once.Release();
        }
    }

    private static async Task<TimeSpan?> MeasureAsync(SolidPiece piece)
    {
        if (await piece.PainterAsync().ConfigureAwait(false) is not { } painter)
        {
            return null;
        }

        return await Task.Run(() =>
        {
            var (width, height, _, _) = painter.Canvas(Across);
            var pixels = new uint[width * height];
            var best = TimeSpan.MaxValue;
            for (var i = 0; i < 4; i++) // the first ones also get the code ready
            {
                var from = Stopwatch.GetTimestamp();
                painter.Paint(pixels, Across, 20 * i, 2);
                var took = Stopwatch.GetElapsedTime(from);
                best = took < best ? took : best;
            }

            return best;
        }).ConfigureAwait(false);
    }
}
