// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;

namespace Sample.Models
{
    public partial class Forwarding
    {
        public void Forward(Action<string> sink) => sink(Id);
    }

    public partial class BlockBody
    {
        public void Forward(Action<string> sink)
        {
            sink(Id);
        }
    }

    public partial class StaticMethod
    {
        public static void Forward(Action<string> sink) => sink(string.Empty);
    }

    public partial class NonVoidMethod
    {
        public string Forward(Func<string, string> sink) => sink(Id);
    }

    public partial class MemberArgument
    {
        public void Forward(Action<string> sink) => sink(string.Empty);
    }

    public partial class OtherTarget
    {
        public void Forward(Action<string> sink) => GC.KeepAlive(Id);
    }
}
