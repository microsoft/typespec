#nullable disable

using System;
using System.ClientModel.Primitives;
using System.Xml;

namespace Sample.Models;

public partial class InnerModel
{
    internal virtual void XmlModelWriteCore(XmlWriter writer, ModelReaderWriterOptions options)
    {
    }
}
