using System.Globalization;
using System.Text;

namespace Tekium.Commander.Testing;

/// <summary>
/// Small PDFs written by hand, with a correct cross-reference table: each page blue on its left half and red on its
/// right, so where each colour lands says how the page was drawn.
/// </summary>
public static class PdfBytes
{
    /// <summary>One page per entry: its media box in points and its /Rotate.</summary>
    public static byte[] Pages(params (double Width, double Height, int Rotate)[] pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var withText = new (double, double, int, (double, double, string)[])[pages.Length];
        for (int i = 0; i < pages.Length; i++)
        {
            withText[i] = (pages[i].Width, pages[i].Height, pages[i].Rotate, []);
        }

        return Text(withText);
    }

    /// <summary>
    /// Pages as <see cref="Pages"/> draws them, with lines of Helvetica 12 pt over the colours: each at a point from the
    /// page's bottom left corner, in PDF units. The text is ASCII, written as a PDF string.
    /// </summary>
    public static byte[] Text(params (double Width, double Height, int Rotate, (double X, double Y, string Text)[] Lines)[] pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            string.Empty,   // the page tree, once the kids are numbered
        };
        var kids = new StringBuilder();
        foreach ((double width, double height, int rotate, (double X, double Y, string Text)[] lines) in pages)
        {
            int pageNumber = objects.Count + 1;
            var content = new StringBuilder(string.Create(
                CultureInfo.InvariantCulture,
                $"0 0 1 rg 0 0 {width / 2} {height} re f 1 0 0 rg {width / 2} 0 {width / 2} {height} re f"));
            foreach ((double x, double y, string text) in lines)
            {
                content.Append(string.Create(CultureInfo.InvariantCulture, $" 0 g BT /F1 12 Tf {x} {y} Td ({text}) Tj ET"));
            }

            objects.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Rotate {rotate} /Contents {pageNumber + 1} 0 R /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> >>"));
            objects.Add(string.Create(CultureInfo.InvariantCulture, $"<< /Length {content.Length} >>\nstream\n{content}\nendstream"));
            kids.Append(CultureInfo.InvariantCulture, $"{pageNumber} 0 R ");
        }

        objects[1] = string.Create(CultureInfo.InvariantCulture, $"<< /Type /Pages /Kids [{kids}] /Count {pages.Length} >>");

        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        int xref = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
        {
            pdf.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}
