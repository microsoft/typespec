namespace Sample
{
    public interface IMetadata
    {
        string GetHttpClient { get; }
    }

    public partial class ParentClient : IMetadata
    {
        string IMetadata.GetHttpClient => "custom";
    }
}
