namespace Erapkey.App.Services
{
    /// <summary>
    /// Turns encoded image bytes (PNG, ICO, JPEG) into an image of the UI framework, which view models expose as
    /// <see cref="object"/> and views bind to (an <c>ImageSource</c> in WPF, an <c>IImage</c> in Avalonia).
    /// </summary>
    public interface IImageDecoder
    {
        /// <summary>Decodes on any thread; the image can be used from any thread. Throws when the bytes are not an image.</summary>
        object Decode(byte[] bytes);
    }
}
