using System;
using System.IO;
using System.Text.Json;

namespace AiCompanion;

/// <summary>
/// Keeps count of what the paid AIs have cost this month, all together, and stops at the limit.
/// Counts a bit high on purpose, so the real bill should come out under it.
/// </summary>
public sealed class Purse
{
    private sealed record Saved(string Month, double Dollars, int Messages);

    // Dollars per million. The listed prices for muse-ember-1.1 are 0.07 and 0.35.
    private const double In = 0.10, Out = 0.50;
    private readonly string path;
    private readonly object gate = new();
    private readonly Func<DateTime> today;
    private Saved now;

    /// <summary>The most it may cost in a month, in dollars.</summary>
    public double Limit = 10;

    /// <summary>Set when the count can't be saved. Better to stop than to lose track.</summary>
    public bool Broken { get; private set; }

    /// <param name="path">Where to keep the count, or empty to keep it only until closing.</param>
    public Purse(string path, Func<DateTime>? today = null)
    {
        this.path = path;
        this.today = today ?? (() => DateTime.Now);
        now = new Saved(Month(), 0, 0);
        try
        {
            if (path.Length > 0 && File.Exists(path)) now = JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) ?? now;
            if (now.Month == null || !double.IsFinite(now.Dollars) || now.Dollars < 0) throw new JsonException();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // No idea what was spent, so no more this session until it's sorted out.
            now = new Saved(Month(), 0, 0);
            Broken = true;
        }
    }

    private string Month() => today().ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    private void Turn() { if (now.Month != Month()) now = new Saved(Month(), 0, 0); }

    public double Spent { get { lock (gate) { Turn(); return now.Dollars; } } }
    public int Messages { get { lock (gate) { Turn(); return now.Messages; } } }

    /// <summary>What one message costs at the very most.</summary>
    /// <param name="price">Dollars per million, in and out. Muse's if it isn't said.</param>
    public static double Cost(double tokensIn, double tokensOut, (double In, double Out)? price = null) => (tokensIn * (price?.In ?? In) + tokensOut * (price?.Out ?? Out)) / 1_000_000;

    /// <summary>
    /// Sets money aside before asking, so several at once can't slip past the limit. False if there isn't enough left.
    /// </summary>
    public bool Reserve(double dollars)
    {
        lock (gate)
        {
            Turn();
            if (Broken || now.Dollars + dollars > Limit) return false;
            now = now with { Dollars = now.Dollars + dollars, Messages = now.Messages + 1 };
            return Save();
        }
    }

    /// <summary>Swaps what was set aside for what it really came to.</summary>
    public void Settle(double reserved, double real)
    {
        lock (gate)
        {
            Turn();
            now = now with { Dollars = Math.Max(0, now.Dollars - reserved + real) };
            Save();
        }
    }

    private bool Save()
    {
        if (path.Length == 0) return true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".new", JsonSerializer.Serialize(now));
            File.Move(path + ".new", path, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Broken = true; return false; }
    }
}
