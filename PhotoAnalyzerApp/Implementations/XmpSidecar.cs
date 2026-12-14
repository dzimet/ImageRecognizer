using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace PhotoAnalyzer.Implementations
{
    public static class XmpSidecar
    {
        public static string PathFor(string imagePath) =>
            Path.ChangeExtension(imagePath, ".xmp");

        public static string BuildPacket(IReadOnlyList<string> keywords, string? description, string creatorTool)
        {
            var sb = new StringBuilder();
            sb.Append("<?xpacket begin=\"").Append('\uFEFF').Append("\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n");
            sb.Append("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\" x:xmptk=\"PhotoAnalyzer\">\n");
            sb.Append(" <rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">\n");
            sb.Append("  <rdf:Description rdf:about=\"\"\n");
            sb.Append("    xmlns:dc=\"http://purl.org/dc/elements/1.1/\"\n");
            sb.Append("    xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\">\n");

            if (!string.IsNullOrWhiteSpace(description))
            {
                sb.Append("   <dc:description><rdf:Alt><rdf:li xml:lang=\"x-default\">")
                  .Append(Escape(description))
                  .Append("</rdf:li></rdf:Alt></dc:description>\n");
            }

            if (keywords.Count > 0)
            {
                sb.Append("   <dc:subject><rdf:Bag>");
                foreach (var keyword in keywords)
                    sb.Append("<rdf:li>").Append(Escape(keyword)).Append("</rdf:li>");
                sb.Append("</rdf:Bag></dc:subject>\n");
            }

            sb.Append("   <xmp:CreatorTool>").Append(Escape(creatorTool)).Append("</xmp:CreatorTool>\n");
            sb.Append("  </rdf:Description>\n");
            sb.Append(" </rdf:RDF>\n");
            sb.Append("</x:xmpmeta>\n");
            sb.Append("<?xpacket end=\"w\"?>\n");
            return sb.ToString();
        }

        public static bool WriteIfChanged(string xmpPath, string packet)
        {
            if (File.Exists(xmpPath))
            {
                try
                {
                    if (File.ReadAllText(xmpPath) == packet) return false;
                }
                catch (IOException) { }
            }
            File.WriteAllText(xmpPath, packet, new UTF8Encoding(false));
            return true;
        }

        public static IReadOnlyList<string> ReadKeywords(string xmpPath)
        {
            var doc = XDocument.Load(xmpPath);
            return doc.Descendants()
                .Where(e => e.Name.LocalName == "li" &&
                            e.Parent?.Name.LocalName == "Bag" &&
                            e.Parent?.Parent?.Name.LocalName == "subject")
                .Select(e => e.Value)
                .ToList();
        }

        public static string? ReadDescription(string xmpPath)
        {
            var doc = XDocument.Load(xmpPath);
            return doc.Descendants()
                .Where(e => e.Name.LocalName == "li" &&
                            e.Parent?.Name.LocalName == "Alt" &&
                            e.Parent?.Parent?.Name.LocalName == "description")
                .Select(e => e.Value)
                .FirstOrDefault();
        }

        public static bool WriteMergedIfChanged(
            string xmpPath,
            IReadOnlyList<string> generatedKeywords,
            string? description,
            string creatorTool,
            bool overwrite = false)
        {
            var keywords = generatedKeywords.ToList();
            if (!overwrite && File.Exists(xmpPath))
            {
                try
                {
                    var existing = ReadKeywords(xmpPath);
                    var existingDescription = ReadDescription(xmpPath);
                    keywords = existing
                        .Concat(keywords.Where(k => !existing.Any(e => string.Equals(e, k, StringComparison.OrdinalIgnoreCase))))
                        .ToList();
                    if (!string.IsNullOrWhiteSpace(existingDescription))
                        description = existingDescription;
                }
                catch (Exception ex) when (ex is XmlException || ex is IOException || ex is UnauthorizedAccessException)
                {
                    // Unreadable/corrupt sidecar: rebuild from generated content.
                }
            }
            return WriteIfChanged(xmpPath, BuildPacket(keywords, description, creatorTool));
        }

        private static string Escape(string value) =>
            new XText(value).ToString();
    }
}
