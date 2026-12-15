public virtual global::System.ClientModel.CollectionResult<global::Sample.Models.Widget> GetWidgets(global::Sample.Models.GetWidgetsOptions options = default, global::System.Threading.CancellationToken cancellationToken = default)
{
    return new global::Sample.TestClient.GetWidgetsCollectionResultOfT(this, _modelReaderWriterOptions, options?.Filter, cancellationToken.ToRequestOptions());
}
