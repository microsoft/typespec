// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public partial class ForwardingPatch
    {
        public void Forward(System.Action<string> sink) => sink(DisplayName);
        public void Name(System.Action<string> sink) => sink(Id);
    }
}
