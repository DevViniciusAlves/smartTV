using System;
using System.IO;
using System.Windows.Media.Imaging;
using QRCoder;

namespace SmartTV.Services;

/// <summary>
/// Generates pairing URLs and QR Code images (PNG bytes or WPF BitmapSource)
/// for pairing a mobile phone with the SmartTV desktop app.
/// </summary>
public sealed class PairingService
{
    /// <summary>
    /// Builds the remote control pairing URL: {RemoteWebBaseUrl}/controle?code={code}
    /// </summary>
    public string BuildPairingUrl(string remoteWebBaseUrl, string code)
    {
        var baseUrl = (remoteWebBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        var encodedCode = Uri.EscapeDataString((code ?? string.Empty).Trim());
        return $"{baseUrl}/controle?code={encodedCode}";
    }

    /// <summary>
    /// Generates a QR Code PNG byte array pointing to {RemoteWebBaseUrl}/controle?code={code}.
    /// </summary>
    public byte[] GenerateQrCodePng(string remoteWebBaseUrl, string code, int pixelsPerModule = 12)
    {
        var url = BuildPairingUrl(remoteWebBaseUrl, code);

        using var generator = new QRCodeGenerator();
        using var qrData = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        using var qrCode = new PngByteQRCode(qrData);
        return qrCode.GetGraphic(pixelsPerModule);
    }

    /// <summary>
    /// Generates a frozen WPF BitmapSource (safe to bind across threads) for the pairing QR Code.
    /// </summary>
    public BitmapSource GenerateQrCodeBitmap(string remoteWebBaseUrl, string code, int pixelsPerModule = 12)
    {
        var pngBytes = GenerateQrCodePng(remoteWebBaseUrl, code, pixelsPerModule);

        using var ms = new MemoryStream(pngBytes);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = ms;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
