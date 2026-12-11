if (value.HasValue)
{
    if ((this.Properties is null))
    {
        Properties = new global::Sample.Models.Details();
    }
    this.Properties.Value = value.Value;
}
