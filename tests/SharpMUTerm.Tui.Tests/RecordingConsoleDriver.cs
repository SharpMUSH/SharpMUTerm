using SharpConsoleUI.Drivers;

namespace SharpMUTerm.Tui.Tests;

/// <summary>
/// A headless driver that remembers every write to the terminal that is not a frame: raw sequences, titles and
/// pointer shapes.
/// <para>
/// It names <c>IConsoleDriver</c> in its base list even though <c>HeadlessConsoleDriver</c> already does, and that is
/// load-bearing. These are <em>default</em> interface methods <c>HeadlessConsoleDriver</c> does not implement, so the
/// interface mapping is fixed at the base class and a matching public method here would never be reached through an
/// <c>IConsoleDriver</c> reference. Re-listing the interface re-runs the mapping.
/// </para>
/// </summary>
internal sealed class RecordingConsoleDriver : HeadlessConsoleDriver, IConsoleDriver
{
    public RecordingConsoleDriver() : base(80, 24)
    {
    }

    /// <summary>Raw sequences, in order.</summary>
    public List<string> Written { get; } = new();

    /// <summary>Every <see cref="IConsoleDriver.SetTitle"/>, null for a restore.</summary>
    public List<string?> Titles { get; } = new();

    /// <summary>Every <see cref="IConsoleDriver.SetPointerShape"/>, null for a reset.</summary>
    public List<string?> Pointers { get; } = new();

    public void WriteRaw(string sequence) => Written.Add(sequence);

    public void WriteClipboardOsc52(string sequence) => Written.Add(sequence);

    public void SetTitle(string? title) => Titles.Add(title);

    public void SetPointerShape(string? shape) => Pointers.Add(shape);
}
