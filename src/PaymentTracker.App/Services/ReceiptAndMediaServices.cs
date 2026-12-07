using PaymentTracker.Core.Enums;
using PaymentTracker.Core.Models;
using PaymentTracker.Core.Services;
using SkiaSharp;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;
using ZXing.QrCode.Internal;
using ZXing.SkiaSharp;

namespace PaymentTracker.App.Services;

public sealed class SkiaProofImageService : IProofImageService
{
    public async Task<string> SaveCompressedProofAsync(Stream sourceStream, string folderName, string prefix)
    {
        var dir = Path.Combine(FileSystem.AppDataDirectory, folderName);
        Directory.CreateDirectory(dir);

        using var ms = new MemoryStream();
        await sourceStream.CopyToAsync(ms);
        ms.Position = 0;

        using var original = SKBitmap.Decode(ms)
                             ?? throw new DomainRuleException("Selected file is not a valid image.");

        const int maxEdge = 1600;
        SKBitmap toEncode = original;
        SKBitmap? resized = null;

        if (original.Width > maxEdge || original.Height > maxEdge)
        {
            var ratio = Math.Min((float)maxEdge / original.Width, (float)maxEdge / original.Height);
            var targetW = Math.Max(1, (int)Math.Round(original.Width * ratio));
            var targetH = Math.Max(1, (int)Math.Round(original.Height * ratio));
            resized = original.Resize(new SKImageInfo(targetW, targetH), SKSamplingOptions.Default);
            if (resized is not null)
            {
                toEncode = resized;
            }
        }

        try
        {
            using var image = SKImage.FromBitmap(toEncode);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 80);
            var fileName = $"{prefix}_{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.jpg";
            var fullPath = Path.Combine(dir, fileName);
            await File.WriteAllBytesAsync(fullPath, data.ToArray());
            return fullPath;
        }
        finally
        {
            resized?.Dispose();
        }
    }
}

public sealed class SkiaReceiptRendererService : IReceiptRendererService
{
    public byte[] RenderPaymentReceiptPng(Payment payment, Room room)
    {
        const int width = 960;
        var extraRows = payment.Items is { Count: > 0 } ? payment.Items.Count * 42 : 0;
        var height = 1480 + extraRows;
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Clear(SKColor.Parse("#F8FAFC"));

        var cardRect = new SKRoundRect(new SKRect(48, 48, width - 48, height - 48), 28);
        using (var cardPaint = new SKPaint { Color = SKColors.White, IsAntialias = true })
        {
            canvas.DrawRoundRect(cardRect, cardPaint);
        }
        using (var borderPaint = new SKPaint { Color = SKColor.Parse("#CBD5E1"), Style = SKPaintStyle.Stroke, StrokeWidth = 2, IsAntialias = true })
        {
            canvas.DrawRoundRect(cardRect, borderPaint);
        }

        var statusHex = payment.Status switch
        {
            PaymentStatus.Voided => "#B91C1C",
            PaymentStatus.Partial => "#B45309",
            _ => "#15803D"
        };

        using var titleFont = CreateFont(36, SKFontStyleWeight.Bold);
        using var titlePaint = CreateFillPaint("#0F172A");

        using var subFont = CreateFont(24, SKFontStyleWeight.Normal);
        using var subPaint = CreateFillPaint("#475569");

        using var monoFont = CreateFont(26, SKFontStyleWeight.SemiBold);
        using var monoPaint = CreateFillPaint("#0F172A");

        using var amountFont = CreateFont(56, SKFontStyleWeight.Bold);
        using var amountPaint = CreateFillPaint("#0F172A");

        using var labelFont = CreateFont(22, SKFontStyleWeight.Medium);
        using var labelPaint = CreateFillPaint("#64748B");

        float y = 120;
        canvas.DrawText(room.Name, 90, y, SKTextAlign.Left, titleFont, titlePaint);
        y += 38;
        if (!string.IsNullOrWhiteSpace(room.OrganizationSubtitle))
        {
            canvas.DrawText(room.OrganizationSubtitle, 90, y, SKTextAlign.Left, subFont, subPaint);
            y += 36;
        }

        using (var badgePaint = new SKPaint { Color = SKColor.Parse(statusHex), IsAntialias = true })
        {
            canvas.DrawRoundRect(new SKRoundRect(new SKRect(90, y, 310, y + 48), 24), badgePaint);
        }
        using (var badgeFont = CreateFont(24, SKFontStyleWeight.Bold))
        using (var badgeTextPaint = CreateFillPaint("#FFFFFF"))
        {
            canvas.DrawText(payment.Status.ToString().ToUpperInvariant(), 120, y + 32, SKTextAlign.Left, badgeFont, badgeTextPaint);
        }

        y += 90;
        canvas.DrawText("AMOUNT PAID", 90, y, SKTextAlign.Left, labelFont, labelPaint);
        y += 64;
        canvas.DrawText(CurrencyFormatter.FormatPhp(payment.Amount), 90, y, SKTextAlign.Left, amountFont, amountPaint);
        y += 40;

        DrawPerforatedLine(canvas, 80, width - 80, y);
        y += 54;

        DrawRow(canvas, "Receipt No.", payment.ReceiptNo, 90, width - 90, ref y, labelFont, labelPaint, monoFont, monoPaint);
        DrawRow(canvas, "Student", payment.FullName, 90, width - 90, ref y, labelFont, labelPaint, titleFont, titlePaint);
        if (!string.IsNullOrWhiteSpace(payment.StudentNumber))
        {
            DrawRow(canvas, "Student No.", payment.StudentNumber, 90, width - 90, ref y, labelFont, labelPaint, monoFont, monoPaint);
        }
        DrawRow(canvas, "Folder", payment.SectionName, 90, width - 90, ref y, labelFont, labelPaint, subFont, subPaint);
        if (payment.Items is { Count: > 0 })
        {
            foreach (var item in payment.Items)
            {
                var itemLabel = string.IsNullOrWhiteSpace(item.CategoryName) ? "Item" : item.CategoryName;
                DrawRow(canvas, itemLabel, $"{item.ItemName} x{item.Quantity} — {CurrencyFormatter.FormatPhp(item.LineTotal)}", 90, width - 90, ref y, labelFont, labelPaint, subFont, subPaint);
            }
        }
        else
        {
            DrawRow(canvas, "Purpose", payment.Purpose, 90, width - 90, ref y, labelFont, labelPaint, subFont, subPaint);
        }
        DrawRow(canvas, "Mode", payment.PaymentMode, 90, width - 90, ref y, labelFont, labelPaint, subFont, subPaint);

        var hasProof = !string.IsNullOrWhiteSpace(payment.LocalProofPath) || !string.IsNullOrWhiteSpace(payment.RemoteProofUrl);
        DrawRow(
            canvas,
            "Reference",
            PaymentValidationHelper.FormatReferenceDisplay(payment.PaymentMode, payment.ReferenceNumber, hasProof),
            90, width - 90, ref y, labelFont, labelPaint, monoFont, monoPaint);

        if (payment.IsPartial)
        {
            DrawRow(canvas, "Remaining", CurrencyFormatter.FormatPhp(payment.RemainingBalance), 90, width - 90, ref y, labelFont, labelPaint, monoFont, monoPaint);
        }

        DrawRow(canvas, "Recorded By", payment.ActorAttribution, 90, width - 90, ref y, labelFont, labelPaint, subFont, subPaint);
        DrawRow(canvas, "Issued", CurrencyFormatter.FormatDateTime(payment.CreatedAt), 90, width - 90, ref y, labelFont, labelPaint, subFont, subPaint);

        y += 20;
        DrawPerforatedLine(canvas, 80, width - 80, y);
        y += 32;

        using (var qrBitmap = GenerateQrBitmap(payment.QrPayload, 280))
        {
            if (qrBitmap is not null)
            {
                using var qrImage = SKImage.FromBitmap(qrBitmap);
                var x = (width - qrBitmap.Width) / 2f;
                canvas.DrawImage(qrImage, x, y, SKSamplingOptions.Default);
                y += qrBitmap.Height + 28;
            }
        }

        if (!string.IsNullOrWhiteSpace(room.ReceiptFooterNote))
        {
            canvas.DrawText(room.ReceiptFooterNote, 90, y + 18, SKTextAlign.Left, subFont, subPaint);
        }

        using var img = surface.Snapshot();
        using var png = img.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    public byte[] RenderTurnoverSlipPng(CashTurnover turnover, Room room)
    {
        const int width = 960;
        const int height = 1280;
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Clear(SKColor.Parse("#F8FAFC"));

        var cardRect = new SKRoundRect(new SKRect(48, 48, width - 48, height - 48), 28);
        using (var cardPaint = new SKPaint { Color = SKColors.White, IsAntialias = true })
        {
            canvas.DrawRoundRect(cardRect, cardPaint);
        }

        using var titleFont = CreateFont(36, SKFontStyleWeight.Bold);
        using var titlePaint = CreateFillPaint("#0F172A");

        using var subFont = CreateFont(24, SKFontStyleWeight.Normal);
        using var subPaint = CreateFillPaint("#475569");

        using var monoFont = CreateFont(26, SKFontStyleWeight.SemiBold);
        using var monoPaint = CreateFillPaint("#0F172A");

        using var labelFont = CreateFont(22, SKFontStyleWeight.Medium);
        using var labelPaint = CreateFillPaint("#64748B");

        float y = 120;
        canvas.DrawText("CASH TURNOVER SLIP", 90, y, SKTextAlign.Left, titleFont, titlePaint);
        y += 42;
        canvas.DrawText(room.Name, 90, y, SKTextAlign.Left, subFont, subPaint);
        y += 40;
        DrawPerforatedLine(canvas, 80, width - 80, y);
        y += 54;

        DrawRow(canvas, "Slip No.", turnover.SlipNo, 90, width - 90, ref y, labelFont, labelPaint, monoFont, monoPaint);
        DrawRow(canvas, "Status", turnover.Status.ToString().ToUpperInvariant(), 90, width - 90, ref y, labelFont, labelPaint, monoFont, monoPaint);
        DrawRow(canvas, "Collector", turnover.CollectorName, 90, width - 90, ref y, labelFont, labelPaint, subFont, subPaint);
        DrawRow(canvas, "Owner", turnover.OwnerName, 90, width - 90, ref y, labelFont, labelPaint, subFont, subPaint);
        DrawRow(canvas, "Expected", CurrencyFormatter.FormatPhp(turnover.ExpectedAmount), 90, width - 90, ref y, labelFont, labelPaint, monoFont, monoPaint);
        DrawRow(canvas, "Counted", CurrencyFormatter.FormatPhp(turnover.CountedAmount), 90, width - 90, ref y, labelFont, labelPaint, monoFont, monoPaint);
        DrawRow(canvas, "Variance", CurrencyFormatter.FormatPhp(turnover.Variance), 90, width - 90, ref y, labelFont, labelPaint, monoFont, monoPaint);
        DrawRow(canvas, "Date", CurrencyFormatter.FormatDateTime(turnover.CreatedAt), 90, width - 90, ref y, labelFont, labelPaint, subFont, subPaint);

        y += 28;
        using (var qrBitmap = GenerateQrBitmap(turnover.QrPayload, 280))
        {
            if (qrBitmap is not null)
            {
                using var qrImage = SKImage.FromBitmap(qrBitmap);
                canvas.DrawImage(qrImage, (width - qrBitmap.Width) / 2f, y, SKSamplingOptions.Default);
            }
        }

        using var img = surface.Snapshot();
        using var png = img.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    public string? DecodeQrFromImageBytes(byte[] imageBytes)
    {
        using var bitmap = SKBitmap.Decode(imageBytes);
        if (bitmap is null) return null;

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
        if (!string.IsNullOrWhiteSpace(result?.Text))
        {
            return result.Text;
        }

        if (bitmap.Width > 1200 || bitmap.Height > 1200)
        {
            using var scaled = bitmap.Resize(new SKImageInfo(bitmap.Width / 2, bitmap.Height / 2), SKSamplingOptions.Default);
            if (scaled is not null)
            {
                return reader.Decode(scaled)?.Text;
            }
        }
        return null;
    }

    private static SKBitmap? GenerateQrBitmap(string payload, int size)
    {
        var writer = new QRCodeWriter();
        var hints = new Dictionary<EncodeHintType, object>
        {
            [EncodeHintType.CHARACTER_SET] = "UTF-8",
            [EncodeHintType.ERROR_CORRECTION] = ErrorCorrectionLevel.M,
            [EncodeHintType.MARGIN] = 1
        };
        var matrix = writer.encode(payload, BarcodeFormat.QR_CODE, size, size, hints);
        var bmp = new SKBitmap(matrix.Width, matrix.Height);
        for (var y = 0; y < matrix.Height; y++)
        {
            for (var x = 0; x < matrix.Width; x++)
            {
                bmp.SetPixel(x, y, matrix[x, y] ? SKColors.Black : SKColors.White);
            }
        }
        return bmp;
    }

    private static void DrawPerforatedLine(SKCanvas canvas, float x1, float x2, float y)
    {
        using var dash = new SKPaint
        {
            Color = SKColor.Parse("#CBD5E1"),
            StrokeWidth = 2,
            PathEffect = SKPathEffect.CreateDash([12, 10], 0),
            IsAntialias = true
        };
        canvas.DrawLine(x1, y, x2, y, dash);
    }

    private static void DrawRow(
        SKCanvas canvas,
        string label,
        string value,
        float left,
        float right,
        ref float y,
        SKFont labelFont,
        SKPaint labelPaint,
        SKFont valFont,
        SKPaint valPaint)
    {
        canvas.DrawText(label, left, y, SKTextAlign.Left, labelFont, labelPaint);
        var textWidth = valFont.MeasureText(value);
        var valX = Math.Max(left + 180, right - textWidth);
        canvas.DrawText(value, valX, y, SKTextAlign.Left, valFont, valPaint);
        y += 52;
    }

    private static SKFont CreateFont(float size, SKFontStyleWeight weight) =>
        new(SKTypeface.FromFamilyName("sans-serif", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright), size);

    private static SKPaint CreateFillPaint(string hex) => new()
    {
        Color = SKColor.Parse(hex),
        IsAntialias = true
    };
}

public sealed class GallerySaveService : IGallerySaveService
{
    public async Task<string> SavePngAsync(byte[] pngBytes, string fileName)
    {
#if ANDROID
        var context = Platform.AppContext;
        var resolver = context.ContentResolver!;
        var values = new Android.Content.ContentValues();
        values.Put(Android.Provider.MediaStore.IMediaColumns.DisplayName, fileName);
        values.Put(Android.Provider.MediaStore.IMediaColumns.MimeType, "image/png");
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            values.Put(Android.Provider.MediaStore.IMediaColumns.RelativePath, "Pictures/PaymentTracker");
            values.Put(Android.Provider.MediaStore.IMediaColumns.IsPending, 1);
        }
        var uri = resolver.Insert(Android.Provider.MediaStore.Images.Media.ExternalContentUri!, values)
                  ?? throw new IOException("Could not create MediaStore entry.");
        await using (var stream = resolver.OpenOutputStream(uri)!)
        {
            await stream.WriteAsync(pngBytes);
        }
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var done = new Android.Content.ContentValues();
            done.Put(Android.Provider.MediaStore.IMediaColumns.IsPending, 0);
            resolver.Update(uri, done, null, null);
        }
        return $"Pictures/PaymentTracker/{fileName}";
#elif WINDOWS || IOS || MACCATALYST
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "PaymentTracker");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        await File.WriteAllBytesAsync(path, pngBytes);
        return path;
#else
        var dir = Path.Combine(FileSystem.AppDataDirectory, "Receipts");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        await File.WriteAllBytesAsync(path, pngBytes);
        return path;
#endif
    }
}
