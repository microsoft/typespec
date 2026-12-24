public virtual global::System.ClientModel.ClientResult GetWidget(global::Sample.Models.GetWidgetOptions options = default, global::System.Threading.CancellationToken cancellationToken = default)
{
    return this.GetWidget(options, cancellationToken.ToRequestOptions());
}
