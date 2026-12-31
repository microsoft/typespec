public virtual global::System.ClientModel.Primitives.CollectionResult GetItems(string filter, global::System.ClientModel.Primitives.RequestOptions options)
{
    return new global::Sample.TestClient.GetItemsCollectionResult(this, default, filter, options, _modelReaderWriterOptions);
}
public virtual global::System.ClientModel.Primitives.AsyncCollectionResult GetItemsAsync(string filter, global::System.ClientModel.Primitives.RequestOptions options)
{
    return new global::Sample.TestClient.GetItemsAsyncCollectionResult(this, default, filter, options, _modelReaderWriterOptions);
}
public virtual global::System.ClientModel.CollectionResult<global::Sample.Models.Item> GetItems(string filter = default, global::System.Threading.CancellationToken cancellationToken = default)
{
    return new global::Sample.TestClient.GetItemsCollectionResultOfT(this, default, filter, cancellationToken.ToRequestOptions(), _modelReaderWriterOptions);
}
public virtual global::System.ClientModel.AsyncCollectionResult<global::Sample.Models.Item> GetItemsAsync(string filter = default, global::System.Threading.CancellationToken cancellationToken = default)
{
    return new global::Sample.TestClient.GetItemsAsyncCollectionResultOfT(this, default, filter, cancellationToken.ToRequestOptions(), _modelReaderWriterOptions);
}
