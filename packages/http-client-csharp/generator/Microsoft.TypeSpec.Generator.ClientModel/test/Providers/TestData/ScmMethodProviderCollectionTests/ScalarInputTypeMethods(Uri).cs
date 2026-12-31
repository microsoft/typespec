global::Sample.Argument.AssertNotNull(value, nameof(value));

global::Sample.Utf8JsonBinaryContent content = new global::Sample.Utf8JsonBinaryContent();
content.JsonWriter.WriteStringValue(value.IsAbsoluteUri ? value.AbsoluteUri : value.OriginalString);
return this.PutScalar(content, cancellationToken.ToRequestOptions());
