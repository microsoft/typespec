---
changeKind: dependencies
packages:
  - "@typespec/compiler"
---

Remove the `tar` dependency by extracting package manager tarballs internally. Downloads are
limited to 64 MiB compressed and 128 MiB decompressed, with a maximum 1000:1 decompression ratio.
Invalid entry sizes, repeated PAX headers for the same entry and entries that would escape the
install directory are rejected. A pinned `packageManager` hash is now verified before the tarball is
extracted.
