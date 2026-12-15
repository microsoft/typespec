// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.ClientModel.Primitives;
using NUnit.Framework;
using Sample.Models;

namespace Sample
{
    public partial class SampleContext
    {
        public static SampleContext Default { get; } = new SampleContext();
    }

    public static class ExplicitCanonicalAliasRuntime
    {
        public static void Run(bool collisionName)
        {
            if (collisionName)
            {
                var collision = new CollisionPayload { Renamed = "wire", CollisionPayloadProperty = "independent" };
                Assert.AreEqual("{\"collisionPayload\":\"wire\"}", ((IPersistableModel<CollisionPayload>)collision).Write(new ModelReaderWriterOptions("W")).ToString());
                var collisionRead = ((IPersistableModel<CollisionPayload>)collision).Create(BinaryData.FromString("{\"collisionPayload\":\"read\"}"), new ModelReaderWriterOptions("J"));
                Assert.AreEqual("read", collisionRead.Renamed);
                Assert.IsNull(collisionRead.CollisionPayloadProperty);
                return;
            }
            var value = new Payload { Renamed = "wire", foo = "independent" };
            Assert.AreEqual("{\"foo\":\"wire\"}", ((IPersistableModel<Payload>)value).Write(new ModelReaderWriterOptions("W")).ToString());
            var read = ((IPersistableModel<Payload>)value).Create(BinaryData.FromString("{\"foo\":\"read\"}"), new ModelReaderWriterOptions("J"));
            Assert.AreEqual("read", read.Renamed);
            Assert.IsNull(read.foo);
        }
    }
}
