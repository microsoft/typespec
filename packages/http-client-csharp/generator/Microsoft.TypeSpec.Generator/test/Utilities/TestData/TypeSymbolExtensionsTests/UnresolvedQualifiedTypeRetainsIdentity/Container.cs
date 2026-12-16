public class Outer
{
    public class Inner { }
}

namespace Sample
{
    public class Container
    {
        public Azure.ResponseError Value { get; set; }
        public global::Outer.Inner Nested { get; set; }
    }
}
