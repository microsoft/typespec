#nullable disable

using System;
using System.ClientModel.Primitives;
using System.Xml;

namespace Sample.Models;

public partial class InnerModel
{
    protected virtual void XmlModelWriteCore(XmlWriter writer, ModelReaderWriterOptions options)
    {
    }
}
