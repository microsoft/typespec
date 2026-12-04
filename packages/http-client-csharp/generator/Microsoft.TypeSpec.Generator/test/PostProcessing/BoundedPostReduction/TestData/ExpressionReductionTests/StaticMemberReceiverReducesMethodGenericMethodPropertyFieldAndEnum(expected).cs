using System;
using System.Text.Json;
namespace Example
{
    public enum Kind { Alpha }
    public class Clock { public static int Tick = 1; public static int Now() => Tick; }
    public class C
    {
        public int M1() => Clock.Now();
        public int M2() => Clock.Tick;
        public Kind M3() => Kind.Alpha;
        public T[] M4<T>() => Array.Empty<T>();
        public JsonDocument M5(string s) => JsonDocument.Parse(s);
    }
}