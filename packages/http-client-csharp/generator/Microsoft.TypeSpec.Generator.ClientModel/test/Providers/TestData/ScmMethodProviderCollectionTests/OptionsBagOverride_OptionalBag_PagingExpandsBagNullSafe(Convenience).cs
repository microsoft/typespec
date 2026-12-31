public virtual global::System.ClientModel.CollectionResult<global::Sample.Models.Widget> GetWidgets(global::Sample.Models.GetWidgetsOptions options = default, global::System.Threading.CancellationToken cancellationToken = default)
{
    return new global::Sample.TestClient.GetWidgetsCollectionResultOfT(this, options?.Filter, cancellationToken.ToRequestOptions(), _modelReaderWriterOptions);
}
