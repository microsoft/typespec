global::Sample.Argument.AssertNotNull(options, nameof(options));

return this.GetWidget(options.Id, options.Count, options.Filter, cancellationToken.ToRequestOptions());
