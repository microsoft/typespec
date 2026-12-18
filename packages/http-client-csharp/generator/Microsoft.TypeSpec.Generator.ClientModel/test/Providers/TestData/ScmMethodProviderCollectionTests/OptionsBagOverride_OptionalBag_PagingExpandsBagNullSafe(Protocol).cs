public virtual global::System.ClientModel.Primitives.CollectionResult GetWidgets(global::Sample.Models.GetWidgetsOptions options, global::System.ClientModel.Primitives.RequestOptions requestOptions)
{
    return new global::Sample.TestClient.GetWidgetsCollectionResult(this, options?.Filter, requestOptions);
}
