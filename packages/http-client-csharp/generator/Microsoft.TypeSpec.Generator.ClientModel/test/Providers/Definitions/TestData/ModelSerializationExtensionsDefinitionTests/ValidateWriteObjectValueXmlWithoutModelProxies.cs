public static void WriteObjectValue<T>(this global::System.Xml.XmlWriter writer, T value, global::System.ClientModel.Primitives.ModelReaderWriterOptions options = ((global::System.ClientModel.Primitives.ModelReaderWriterOptions)null), string nameHint = ((string)null))
{
    switch (value)
    {
        case global::System.ClientModel.Primitives.IPersistableModel<T> persistableModel:
            options ??= global::Sample.ModelSerializationExtensions.WireOptions;
            if (((options.Format == "W") && (persistableModel.GetFormatFromOptions(options) != "X")))
            {
                options = global::System.ClientModel.Primitives.ModelReaderWriterOptions.Xml;
            }
            global::System.BinaryData data = global::System.ClientModel.Primitives.ModelReaderWriter.Write(persistableModel, options, global::Sample.SampleContext.Default);
            using (global::System.IO.Stream stream = data.ToStream())
            {
                using (global::System.Xml.XmlReader reader = global::System.Xml.XmlReader.Create(stream, XmlReaderSettings))
                {
                    reader.MoveToContent();
                    if ((nameHint != null))
                    {
                        writer.WriteStartElement(reader.Prefix, nameHint, reader.NamespaceURI);
                        writer.WriteAttributes(reader, true);
                    }
                    else
                    {
                        while (reader.MoveToNextAttribute())
                        {
                            if ((reader.NamespaceURI == global::System.Xml.Linq.XNamespace.Xmlns.NamespaceName))
                            {
                                continue;
                            }
                            if (((reader.LocalName == "type") && (reader.NamespaceURI == global::System.Xml.Schema.XmlSchema.InstanceNamespace)))
                            {
                                string typeName = reader.Value;
                                int separator = typeName.IndexOf(':');
                                string typeNamespace = reader.LookupNamespace((separator < 0) ? string.Empty : typeName.Substring(0, separator));
                                if ((typeNamespace != null))
                                {
                                    writer.WriteStartAttribute(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                                    writer.WriteQualifiedName(typeName.Substring((separator + 1)), typeNamespace);
                                    writer.WriteEndAttribute();
                                    continue;
                                }
                            }
                            writer.WriteAttributeString(reader.Prefix, reader.LocalName, reader.NamespaceURI, reader.Value);
                        }
                        reader.MoveToElement();
                    }
                    if (!reader.IsEmptyElement)
                    {
                        reader.ReadStartElement();
                        while ((reader.NodeType != global::System.Xml.XmlNodeType.EndElement))
                        {
                            writer.WriteNode(reader, true);
                        }
                    }
                    if ((nameHint != null))
                    {
                        writer.WriteEndElement();
                    }
                }
            }
            return;
        default:
            throw new global::System.NotSupportedException($"Not supported type {typeof(T)}");
    }
}
