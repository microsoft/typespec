namespace Sample
{
    internal partial class ParentClient
    {
        private SubClient CallInternalAccessor() => GetSubClient(__PARAMETER__: "stream");
    }

    public partial class SampleClientOptions
    {
    }
}
