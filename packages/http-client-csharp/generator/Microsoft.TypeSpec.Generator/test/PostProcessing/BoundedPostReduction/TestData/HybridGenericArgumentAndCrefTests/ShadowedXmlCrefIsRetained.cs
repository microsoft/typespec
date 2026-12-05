namespace Example
{
    public class Cat {}
    public class Outer
    {
        public class Cat {}
        /// <summary><see cref="global::Example.Cat"/></summary>
        public void M() {}
    }
}