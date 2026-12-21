using System;
using System.IO;
using System.Text;
using System.Xml;

namespace QuickSave.Core;

/// <summary>Lightweight, non-loading XML well-formedness and root-element probe.</summary>
internal static class XmlRootProbe
{
    public static XmlProbeResult Probe(byte[] bytes)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
            CloseInput = true,
            MaxCharactersInDocument = 0,
        };

        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using XmlReader reader = XmlReader.Create(stream, settings);
            string root = string.Empty;
            long elements = 0;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    if (elements == 0)
                    {
                        root = reader.Name;
                    }

                    elements++;
                }
            }

            if (root.Length == 0)
            {
                return new XmlProbeResult(false, string.Empty, 0, "XML document has no root element");
            }

            return new XmlProbeResult(true, root, elements, string.Empty);
        }
        catch (Exception ex)
        {
            return new XmlProbeResult(false, string.Empty, 0, ex.GetType().Name + ": " + ex.Message);
        }
    }

    public static XmlProbeResult ProbeFile(string path)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
            CloseInput = true,
        };

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
            using XmlReader reader = XmlReader.Create(stream, settings);
            string root = string.Empty;
            long elements = 0;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    if (elements == 0)
                    {
                        root = reader.Name;
                    }

                    elements++;
                }
            }

            if (root.Length == 0)
            {
                return new XmlProbeResult(false, string.Empty, 0, "XML document has no root element");
            }

            return new XmlProbeResult(true, root, elements, string.Empty);
        }
        catch (Exception ex)
        {
            return new XmlProbeResult(false, string.Empty, 0, ex.GetType().Name + ": " + ex.Message);
        }
    }
}

internal readonly struct XmlProbeResult
{
    public XmlProbeResult(bool ok, string rootName, long elementCount, string error)
    {
        this.Ok = ok;
        this.RootName = rootName;
        this.ElementCount = elementCount;
        this.Error = error;
    }

    public bool Ok { get; }

    public string RootName { get; }

    public long ElementCount { get; }

    public string Error { get; }
}
