namespace Sample
{
    public static class PartialConstructorConsumer
    {
        public static TestClient Create() => new TestClient(
            new System.Uri("https://example.test"),
            sourceIOStream: "stream-value",
            tenant: "tenant-value");
    }
}
