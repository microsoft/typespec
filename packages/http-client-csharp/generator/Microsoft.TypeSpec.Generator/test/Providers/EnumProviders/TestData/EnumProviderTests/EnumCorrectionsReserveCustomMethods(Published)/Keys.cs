// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

namespace Sample.Models
{
    public readonly partial struct Keys
    {
        private const string IOStreamValue = "wire";
        public static Keys IOStream { get; } = new Keys(IOStreamValue);
        public Keys(string value) { }
    }
}
