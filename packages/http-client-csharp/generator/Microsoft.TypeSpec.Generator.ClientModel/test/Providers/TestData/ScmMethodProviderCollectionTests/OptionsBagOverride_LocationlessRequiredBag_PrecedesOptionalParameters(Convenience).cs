public virtual global::System.ClientModel.ClientResult GetWidget(global::Sample.Models.GetWidgetOptions options, string filter = default, global::System.Threading.CancellationToken cancellationToken = default)
{
    global::Sample.Argument.AssertNotNull(options, nameof(options));

    return this.GetWidget(options, filter, cancellationToken.ToRequestOptions());
}
