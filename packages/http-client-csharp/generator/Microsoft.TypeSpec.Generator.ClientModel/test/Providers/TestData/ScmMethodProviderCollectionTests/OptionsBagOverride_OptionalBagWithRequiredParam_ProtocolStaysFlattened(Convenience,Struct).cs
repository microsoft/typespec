public virtual global::System.ClientModel.ClientResult GetWidget(global::Sample.Models.GetWidgetOptions? options = default, global::System.Threading.CancellationToken cancellationToken = default)
{
    global::Sample.Argument.AssertNotNull(options, nameof(options));

    return this.GetWidget(options.Value.Id, options.Value.Count, options.Value.Filter, cancellationToken.ToRequestOptions());
}
