global::Sample.Argument.AssertNotNull(endpoint, nameof(endpoint));

options ??= new global::Sample.TestClientOptions();

_endpoint = endpoint;
#pragma warning disable SCME0007 // This generated code depends on experimental functionality.
_modelReaderWriterOptions = options.TryCreateModelReaderWriterOptions("W", out global::System.ClientModel.Primitives.ModelReaderWriterOptions modelReaderWriterOptions) ? modelReaderWriterOptions : global::Sample.ModelSerializationExtensions.WireOptions;
#pragma warning restore SCME0007 // This generated code depends on experimental functionality.
if ((authenticationPolicy != null))
{
    Pipeline = global::System.ClientModel.Primitives.ClientPipeline.Create(options, Array.Empty<global::System.ClientModel.Primitives.PipelinePolicy>(), new global::System.ClientModel.Primitives.PipelinePolicy[] { new global::System.ClientModel.Primitives.UserAgentPolicy(typeof(global::Sample.TestClient).Assembly), authenticationPolicy }, Array.Empty<global::System.ClientModel.Primitives.PipelinePolicy>());
}
else
{
    Pipeline = global::System.ClientModel.Primitives.ClientPipeline.Create(options, Array.Empty<global::System.ClientModel.Primitives.PipelinePolicy>(), new global::System.ClientModel.Primitives.PipelinePolicy[] { new global::System.ClientModel.Primitives.UserAgentPolicy(typeof(global::Sample.TestClient).Assembly) }, Array.Empty<global::System.ClientModel.Primitives.PipelinePolicy>());
}
