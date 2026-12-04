using System;
namespace Example
{
    public class C
    {
        public Exception Witness;
        public object M(object value)
        {
            global::System.Exception seed = default;
            return Pass(typeof(global::System.Exception));
        }
        private object Pass(object value) => value;
    }
}