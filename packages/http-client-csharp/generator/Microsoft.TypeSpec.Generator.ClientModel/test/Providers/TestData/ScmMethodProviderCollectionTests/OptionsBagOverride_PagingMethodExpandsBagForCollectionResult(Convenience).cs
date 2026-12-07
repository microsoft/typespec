global::Sample.Argument.AssertNotNull(options, nameof(options));

return new global::Sample.TestClient.GetWidgetsCollectionResultOfT(this, _modelReaderWriterOptions, options.Id, options.Filter, cancellationToken.ToRequestOptions());
