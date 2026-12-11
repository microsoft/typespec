public virtual global::System.ClientModel.ClientResult GetWidget(global::Sample.Models.GetWidgetOptions options, global::System.ClientModel.Primitives.RequestOptions requestOptions)
{
    global::Sample.Argument.AssertNotNull(options, nameof(options));

    using global::System.ClientModel.Primitives.PipelineMessage message = this.CreateGetWidgetRequest(options.Id, options.Count, options.Filter, requestOptions);
    return global::System.ClientModel.ClientResult.FromResponse(Pipeline.ProcessMessage(message, requestOptions));
}
