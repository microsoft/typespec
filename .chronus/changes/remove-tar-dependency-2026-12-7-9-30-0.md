---
changeKind: dependencies
packages:
  - "@typespec/compiler"
---

Remove the `tar` dependency by extracting package manager tarballs internally. Downloads are
limited to 64 MiB compressed and 128 MiB decompressed, with a maximum 1000:1 decompression ratio.
Invalid entry sizes and repeated PAX headers for the same entry are rejected.
