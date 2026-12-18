// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public interface IStaticHelper
    {
        static abstract string Helper { get; }
    }

    public partial class StaticInterfaceMiddle : IStaticHelper
    {
        static string IStaticHelper.Helper => "default";
    }
}
