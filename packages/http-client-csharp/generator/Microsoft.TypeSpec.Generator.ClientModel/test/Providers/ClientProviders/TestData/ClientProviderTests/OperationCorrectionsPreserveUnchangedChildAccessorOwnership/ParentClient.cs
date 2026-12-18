namespace Sample
{
    public partial class ParentClient
    {
        public System.ClientModel.ClientResult CallOperation() => __OPERATION__();
        public HttpClient CallChild() => GetHttpClient();
    }
}
