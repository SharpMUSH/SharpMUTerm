using SharpConsoleUI;
using SharpConsoleUI.Controls;
using SharpMUTerm.Core.Text;

namespace SharpMUTerm.Tui;

/// <summary>
/// Marks the words the composer's dictionary does not know, through the editor's syntax-highlighting hook.
/// </summary>
/// <remarks>
/// A colour and an underline (a token carries decorations since SharpConsoleUI 2.12), so a misspelling is still
/// marked on a terminal or for a reader that does not tell the warning ink from the text's. <see cref="ScreenPalette.Warn"/> on
/// <see cref="ScreenPalette.EditBg"/> is the pair the settings screens already use for a refused value;
/// <paramref name="marked"/> is that warning resolved for the app's theme (<see cref="ScreenTheme"/>).
/// </remarks>
internal sealed class SpellingHighlighter(SpellChecker checker, Color marked) : ISyntaxHighlighter
{
    public (IReadOnlyList<SyntaxToken> Tokens, SyntaxLineState EndState) Tokenize(string line, int lineIndex, SyntaxLineState startState) =>
        (checker.Misspellings(line).Select(m => new SyntaxToken(m.Start, m.Length, marked) { Decorations = TextDecoration.Underline }).ToArray(), startState);
}
