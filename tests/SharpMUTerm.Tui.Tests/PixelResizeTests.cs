using SharpConsoleUI.Imaging;

namespace SharpMUTerm.Tui.Tests;

/// <summary>
/// The framework's <see cref="PixelBuffer.Resize"/> is what scales a Sixel overlay and an avatar. Until
/// SharpConsoleUI 2.11 it clamped each side to 500 pixels without saying so, and the client carried its own
/// scaler; these hold the framework to the exact size that retired it.
/// </summary>
public class PixelResizeTests
{
    private static PixelBuffer Gradient(int width, int height)
    {
        var buffer = new PixelBuffer(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                buffer.SetPixel(x, y, new ImagePixel((byte)(x * 255 / (width - 1)), (byte)(y * 255 / (height - 1)), 0));
            }
        }

        return buffer;
    }

    [Test]
    [Arguments(400, 384, 1140, 480)]
    [Arguments(2000, 1000, 912, 384)]
    [Arguments(10, 10, 3, 700)]
    public async Task AStretchIsExactlyTheSizeAskedFor(int fromWidth, int fromHeight, int width, int height)
    {
        var stretched = Gradient(fromWidth, fromHeight).Resize(width, height);

        await Assert.That((stretched.Width, stretched.Height)).IsEqualTo((width, height));
    }

    [Test]
    public async Task TheCornersKeepTheirColoursAndTheMiddleIsBetween()
    {
        var stretched = Gradient(400, 384).Resize(1140, 480);

        await Assert.That(stretched.GetPixel(0, 0)).IsEqualTo(new ImagePixel(0, 0, 0));
        await Assert.That(stretched.GetPixel(1139, 479)).IsEqualTo(new ImagePixel(255, 255, 0));
        await Assert.That((int)stretched.GetPixel(570, 240).R).IsBetween(120, 135);
    }
}
