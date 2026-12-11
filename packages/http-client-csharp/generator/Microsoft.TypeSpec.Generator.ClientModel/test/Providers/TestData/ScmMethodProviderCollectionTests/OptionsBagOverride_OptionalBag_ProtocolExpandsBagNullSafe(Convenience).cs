public virtual global::System.ClientModel.ClientResult GetWidget(string id, global::Sample.Models.GetWidgetOptions options = default, global::System.Threading.CancellationToken cancellationToken = default)
{
    global::Sample.Argument.AssertNotNullOrEmpty(id, nameof(id));

    return this.GetWidget(id, options, cancellationToken.ToRequestOptions());
}
