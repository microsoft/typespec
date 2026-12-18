public virtual global::System.ClientModel.ClientResult GetWidget(global::Sample.Models.GetWidgetOptions options, global::System.Threading.CancellationToken cancellationToken = default)
{
    return this.GetWidget(options, cancellationToken.ToRequestOptions());
}
