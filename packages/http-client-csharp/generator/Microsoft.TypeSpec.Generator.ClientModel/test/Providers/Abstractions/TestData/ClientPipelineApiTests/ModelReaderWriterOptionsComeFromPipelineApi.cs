global::Sample.Argument.AssertNotNull(endpoint, nameof(endpoint));

options ??= new global::Sample.TestClientOptions();

_endpoint = endpoint;
if ((authenticationPolicy != null))
{
    Pipeline = this.GetFakeCreate(options, new string[] { authenticationPolicy });
}
else
{
    Pipeline = this.GetFakeCreate(options, Array.Empty<string>());
}
_modelReaderWriterOptions = options.GetFakeModelReaderWriterOptions();
