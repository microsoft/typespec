namespace External
{
    public class Outer
    {
        public class Middle
        {
            public class Inner
            {
            }
        }
    }

    public class GenericOuter<T>
    {
        public class Inner
        {
        }

        public class Middle<U>
        {
            public class Inner
            {
            }
        }
    }
}
