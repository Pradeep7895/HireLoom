using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Recruitment.Application.Abstractions.Documents;
using UglyToad.PdfPig;

namespace Recruitment.Infrastructure.Documents;

/// <summary>
/// Local document extractor used when Azure Document Intelligence is not configured.
/// Supports PDF (.pdf via PdfPig), Word (.docx via OpenXml), and plain text (.txt/.md/.json/.csv).
/// Rejects unsupported or corrupt binary formats with <see cref="NotSupportedException"/>.
/// </summary>
public class PlainTextDocumentExtractor : IDocumentExtractor
{
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".json", ".csv"
    };

    public async Task<string> ExtractTextAsync(Stream document, string fileName, CancellationToken cancellationToken = default)
    {
        var ext = Path.GetExtension(fileName ?? string.Empty);

        if (string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return ExtractPdf(document);
        }

        if (string.Equals(ext, ".docx", StringComparison.OrdinalIgnoreCase))
        {
            return ExtractDocx(document);
        }

        if (!TextExtensions.Contains(ext))
        {
            throw new NotSupportedException(
                $"Unsupported file type '{(string.IsNullOrEmpty(ext) ? "(none)" : ext)}'. Upload a .pdf, .docx, .txt, .md, .json, or .csv file.");
        }

        using var reader = new StreamReader(document, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var text = (await reader.ReadToEndAsync(cancellationToken)).Trim();

        if (text.Contains('\0'))
        {
            throw new NotSupportedException("The uploaded file appears to be binary rather than valid UTF-8 text.");
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            throw new NotSupportedException("No readable text could be extracted from the uploaded file.");
        }

        return text;
    }

    private static string ExtractPdf(Stream document)
    {
        try
        {
            using var pdf = PdfDocument.Open(document);
            var sb = new StringBuilder();
            foreach (var page in pdf.GetPages())
            {
                if (!string.IsNullOrWhiteSpace(page.Text))
                {
                    sb.AppendLine(page.Text);
                }
            }

            var text = sb.ToString().Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new NotSupportedException("No readable text found in the PDF (it may be scanned or image-only).");
            }

            return text;
        }
        catch (NotSupportedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new NotSupportedException($"Could not read PDF file: {ex.Message}", ex);
        }
    }

    private static string ExtractDocx(Stream document)
    {
        try
        {
            using var wordDoc = WordprocessingDocument.Open(document, isEditable: false);
            var body = wordDoc.MainDocumentPart?.Document?.Body;
            if (body is null)
            {
                throw new NotSupportedException("The DOCX file does not contain a readable document body.");
            }

            var sb = new StringBuilder();
            foreach (var para in body.Elements<Paragraph>())
            {
                var line = para.InnerText;
                if (!string.IsNullOrWhiteSpace(line))
                {
                    sb.AppendLine(line);
                }
            }

            foreach (var table in body.Elements<Table>())
            {
                foreach (var row in table.Elements<TableRow>())
                {
                    var cells = row.Elements<TableCell>()
                        .Select(c => c.InnerText.Trim())
                        .Where(t => t.Length > 0);
                    var line = string.Join(" | ", cells);
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        sb.AppendLine(line);
                    }
                }
            }

            var text = sb.ToString().Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new NotSupportedException("No readable text found in the DOCX file.");
            }

            return text;
        }
        catch (NotSupportedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new NotSupportedException($"Could not read DOCX file: {ex.Message}", ex);
        }
    }
}
