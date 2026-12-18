// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public partial class LazyBase
    {
        public static int Helper => 42;
    }

    public partial class LazyDerived
    {
        public string _collectionPropertiesIsLazy { get; set; }
        public string _collectionPropertiesLazyInstance { get; set; }
        public string _collectionPropertiesIsLazy1 => "shadow";
        public string _collectionPropertiesLazyInstance1 => "shadow";
        public string _collectionPropertiesIsLazy2;
        public string _collectionPropertiesLazyInstance2;
        public string _collectionPropertiesIsLazy3() => "shadow";
        public string _collectionPropertiesLazyInstance3() => "shadow";
    }
}
