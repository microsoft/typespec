#nullable disable

using System;
using System.ClientModel.Primitives;
using System.Xml;

namespace Sample.Models;

public partial class InnerModel : IPersistableModel<InnerModel>
{
    BinaryData IPersistableModel<InnerModel>.Write(ModelReaderWriterOptions options) => BinaryData.Empty;
}
