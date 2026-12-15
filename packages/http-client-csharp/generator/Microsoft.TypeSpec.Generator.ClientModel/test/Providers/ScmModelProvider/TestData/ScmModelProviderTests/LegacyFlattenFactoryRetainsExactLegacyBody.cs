{
    tags ??= new ChangeTrackingDictionary<string, string>();

    return new Payload(
        tags ?? new ChangeTrackingDictionary<string, string>(),
        value is null ? default : new Details(value, ((IDictionary<string, BinaryData>)default)),
        ((IDictionary<string, BinaryData>)default));
}
