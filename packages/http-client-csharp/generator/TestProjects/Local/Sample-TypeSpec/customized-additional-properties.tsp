import "@azure-tools/typespec-client-generator-core";

using Azure.ClientGenerator.Core;

namespace SampleTypeSpec;

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model CustomBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model CustomBagLeaf extends CustomBag {
  leaf: string;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model RenamedBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model RenamedBagLeaf extends RenamedBag {
  leaf: string;
}

@usage(Usage.output | Usage.json)
@access(Access.public)
model OutputCustomBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.output | Usage.json)
@access(Access.public)
model OutputCustomBagLeaf extends OutputCustomBag {
  leaf: string;
}

@usage(Usage.output | Usage.json)
@access(Access.public)
model OutputRenamedBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.output | Usage.json)
@access(Access.public)
model OutputRenamedBagLeaf extends OutputRenamedBag {
  leaf: string;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model FilteredBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model ArrayBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model ConflictBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model KeywordBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model RefStructBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model NullableStructBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model InheritedEnumeratorBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model ObliviousBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model InterfaceEnumeratorBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model PatternOnlyBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.internal)
model MappedElsewhereBag {
  other: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model ExperimentalBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model PlainPatternBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model NullablePatternBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model NullBackingBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model ScalarBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model WrongValueBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model NullableBag {
  name: string;
  ...Record<unknown>;
}

@usage(Usage.input | Usage.output | Usage.json)
@access(Access.public)
model WrappedBag {
  name: string;
  ...Record<unknown>;
}
