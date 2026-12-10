global::Sample.Argument.AssertNotNullOrEmpty(id, nameof(id));

return this.GetWidget(id, options, cancellationToken.ToRequestOptions());
