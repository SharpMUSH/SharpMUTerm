using System.Runtime.CompilerServices;
using SharpConsoleUI.Parsing;

namespace SharpMUTerm.Tui;

/// <summary>
/// Where a wrapped line breaks, for every pane, panel and modal the framework wraps, in every host.
/// </summary>
/// <remarks>
/// <para>
/// MU* output is prose, so a row ends at a space while it has one (<see cref="WhitespaceLineBreakPolicy"/>),
/// as every MU* client and terminal word wrap does. The framework's default also breaks at punctuation,
/// after a hyphen and between a period and a closing quote, which at 81 columns left a lone <c>"</c>
/// on the row under <c>…be on time.</c>. A row with no space (a long URL, a CJK run) still breaks at the
/// framework's own rules before it is cut at the width.
/// </para>
/// <para>
/// A module initializer rather than a line in a composition root, because the policy is process-wide
/// and a wrapped row is cached by the control that drew it: every host, snapshot and test that runs this
/// assembly's code then wraps the same way from its first frame, and nothing that measures a wrap here
/// (<see cref="RisingPictureLayout"/>, the selection copy, the away bar's height) can disagree with the
/// pane it measures.
/// </para>
/// </remarks>
internal static class LineBreaking
{
    /// <summary>The policy this client wraps with.</summary>
    internal static ILineBreakPolicy Policy => WhitespaceLineBreakPolicy.Default;

#pragma warning disable CA2255 // The point is that it runs before any frame, in every host and test.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Install() => MarkupParser.LineBreakPolicy = Policy;
}
