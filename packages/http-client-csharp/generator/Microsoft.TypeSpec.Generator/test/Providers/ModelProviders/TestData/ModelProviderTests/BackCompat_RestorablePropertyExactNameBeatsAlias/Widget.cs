// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public partial class Widget
    {
        public Widget(string name, string ipUrl)
        {
        }

        public string Name { get; }
        public string IPUrl { get; set; }
    }
}
