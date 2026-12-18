public virtual global::System.ClientModel.ClientResult Update(global::Sample.Models.TestModel body = default, global::System.Threading.CancellationToken cancellationToken = default)
{
    using global::System.ClientModel.BinaryContent content = body?.ToBinaryContent(_modelReaderWriterOptions.ToXmlOptions());
    return this.Update(content, cancellationToken.ToRequestOptions());
}
