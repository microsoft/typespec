using System;
using System.Text.Json;
namespace Example
{
    public enum Kind { Alpha }
    public class Clock { public static int Tick = 1; public static int Now() => Tick; }
    public class C
    {
        public int M1() => global::Example.Clock.Now();
        public int M2() => global::Example.Clock.Tick;
        public Kind M3() => global::Example.Kind.Alpha;
        public T[] M4<T>() => global::System.Array.Empty<T>();
        public JsonDocument M5(string s) => global::System.Text.Json.JsonDocument.Parse(s);
    }
}