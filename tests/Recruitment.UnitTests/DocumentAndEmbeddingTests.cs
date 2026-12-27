using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Recruitment.Infrastructure.AI;
using Recruitment.Infrastructure.Documents;
using Xunit;

namespace Recruitment.UnitTests;

public class DocumentAndEmbeddingTests
{
    private readonly PlainTextDocumentExtractor _extractor = new();

    [Fact]
    public async Task ExtractText_PlainText_Succeeds()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("Alice Smith\nSkills: C#, Azure"));
        var text = await _extractor.ExtractTextAsync(stream, "alice.txt");
        Assert.Contains("Alice Smith", text);
    }

    [Fact]
    public async Task ExtractText_ValidPdf_Succeeds()
    {
        using var stream = new MemoryStream(BuildMinimalPdf("Maya Kapoor C# Developer"));
        var text = await _extractor.ExtractTextAsync(stream, "maya.pdf");
        Assert.Contains("Maya Kapoor", text);
    }

    [Fact]
    public async Task ExtractText_ValidDocx_Succeeds()
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document, true))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(
                new Paragraph(new Run(new Text("Rohan Das"))),
                new Paragraph(new Run(new Text("Skills: React, TypeScript")))));
        }

        stream.Position = 0;
        var text = await _extractor.ExtractTextAsync(stream, "rohan.docx");
        Assert.Contains("Rohan Das", text);
        Assert.Contains("TypeScript", text);
    }

    [Fact]
    public async Task ExtractText_CorruptPdf_ThrowsNotSupported()
    {
        using var stream = new MemoryStream(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x01, 0x02, 0xFF });
        await Assert.ThrowsAsync<NotSupportedException>(() => _extractor.ExtractTextAsync(stream, "bad.pdf"));
    }

    [Fact]
    public async Task ExtractText_UnsupportedExtension_ThrowsNotSupported()
    {
        using var stream = new MemoryStream(new byte[] { 1, 2, 3 });
        await Assert.ThrowsAsync<NotSupportedException>(() => _extractor.ExtractTextAsync(stream, "avatar.png"));
    }

    [Fact]
    public async Task ExtractText_BinaryTxt_ThrowsNotSupported()
    {
        using var stream = new MemoryStream(new byte[] { 65, 0, 66 });
        await Assert.ThrowsAsync<NotSupportedException>(() => _extractor.ExtractTextAsync(stream, "bad.txt"));
    }

    [Fact]
    public async Task DeterministicEmbedding_IsStableAndUnitNormalized()
    {
        var gen = new DeterministicEmbeddingGenerator();
        var v1 = await gen.GenerateAsync("C# ASP.NET Core Azure");
        var v2 = await gen.GenerateAsync("C# ASP.NET Core Azure");

        Assert.Equal(384, v1.Length);
        Assert.Equal(v1.ToArray(), v2.ToArray());

        var norm = Math.Sqrt(v1.ToArray().Sum(x => x * x));
        Assert.Equal(1.0, norm, 3);
    }

    private static byte[] BuildMinimalPdf(string text)
    {
        var esc = text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
        var stream = $"BT /F1 12 Tf 72 720 Td ({esc}) Tj ET";
        var objs = new[]
        {
            "1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n",
            "2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj\n",
            "3 0 obj << /Type /Page /Parent 2 0 R /Resources << /Font << /F1 4 0 R >> >> /MediaBox [0 0 612 792] /Contents 5 0 R >> endobj\n",
            "4 0 obj << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> endobj\n",
            $"5 0 obj << /Length {Encoding.ASCII.GetByteCount(stream)} >> stream\n{stream}\nendstream endobj\n"
        };

        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int> { 0 };
        foreach (var o in objs)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append(o);
        }

        var xrefPos = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objs.Length + 1}\n0000000000 65535 f \n");
        for (var i = 1; i <= objs.Length; i++)
        {
            sb.Append($"{offsets[i]:D10} 00000 n \n");
        }

        sb.Append($"trailer << /Size {objs.Length + 1} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }
}
