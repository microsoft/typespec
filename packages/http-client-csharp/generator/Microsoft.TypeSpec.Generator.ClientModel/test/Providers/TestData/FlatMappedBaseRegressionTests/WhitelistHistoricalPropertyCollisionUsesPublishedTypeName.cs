// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public static class Consumer
    {
        public static string Read() => new HttpValue(httpValueProperty: "payload").HTTPValueProperty;
    }
}
