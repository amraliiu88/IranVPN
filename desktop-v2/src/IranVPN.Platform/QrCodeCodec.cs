using SkiaSharp;
using ZXing;
using ZXing.Common;
using ZXing.SkiaSharp;

namespace IranVPN.Platform;

/// <summary>
/// Real QR Code decoder (from image file/bytes) and PNG generator using ZXing.Net + SkiaSharp.
/// </summary>
public static class QrCodeCodec
{
    public static string? DecodeFromFile(string imagePath)
    {
        if (!File.Exists(imagePath)) return null;
        using var stream = File.OpenRead(imagePath);
        return DecodeFromStream(stream);
    }

    public static string? DecodeFromStream(Stream stream)
    {
        using var bitmap = SKBitmap.Decode(stream);
        if (bitmap == null) return null;
        var reader = new BarcodeReader
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                PossibleFormats = [BarcodeFormat.QR_CODE]
            }
        };
        var result = reader.Decode(bitmap);
        return result?.Text;
    }

    public static byte[] EncodeToPng(string payload, int sizePx = 320)
    {
        var writer = new BarcodeWriterPixelData
        {
            Format = BarcodeFormat.QR_CODE,
            Options = new EncodingOptions
            {
                Width = sizePx,
                Height = sizePx,
                Margin = 2,
                PureBarcode = true
            }
        };
        var px = writer.Write(payload);
        using var bmp = new SKBitmap(px.Width, px.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var ptr = bmp.GetPixels();
        System.Runtime.InteropServices.Marshal.Copy(px.Pixels, 0, ptr, px.Pixels.Length);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
