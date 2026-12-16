public virtual global::System.ClientModel.ClientResult GetWidget(global::Sample.Models.GetWidgetOptions options, global::System.ClientModel.Primitives.RequestOptions requestOptions)
{
    using global::System.ClientModel.Primitives.PipelineMessage message = this.CreateGetWidgetRequest(options?.Filter, requestOptions);
    return global::System.ClientModel.ClientResult.FromResponse(Pipeline.ProcessMessage(message, requestOptions));
}
