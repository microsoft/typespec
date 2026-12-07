// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public partial class PublicStaticMiddle
    {
        public static string Helper => "default";
    }

    public partial class InternalStaticMiddle
    {
        internal static string Helper => "default";
    }

    public partial class PrivateStaticMiddle
    {
        private static string Helper => "default";
    }

    public partial class InstancePropertyMiddle
    {
        public string Helper { get; set; }
    }

    public partial class ConstructorMiddle
    {
        public ConstructorMiddle() { }
    }

    public partial class FieldMiddle
    {
        private string _helper;
    }

    public partial class MethodMiddle
    {
        public string Helper() => "default";
    }
}
