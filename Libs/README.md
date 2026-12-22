# Embedded ServerSync

`ServerSync.dll` is the fixed `valheim-1.0.32-r2` build, SHA-256
`b4228ff5275b02fb5ef3e939fb798b10e4178f84c565cee6dc0373731a653f72`.
The previous STUWard input matched the r1 baseline SHA-256
`b4dd786997f4e90d770f09ef3e9d64154754fe7e8edfb4841795751895b35846`.

The build uses upstream `blaxxun-boop/ServerSync`, commit
`c57c2aa54e07cdcc7630d6068699ea781622323e`, with the changes documented in
the [r2 build manifest](ServerSync.manifest.json).
The r2 login buffer delegates to the original socket and keeps the existing
PeerInfo message ordering and public server admin checks.
See `ServerSync.manifest.json` and `ServerSync.LICENSE.txt` for provenance.

The mod compiles and merges the fixed local package **STUWardServerSync 1.0.2**.
Changing this DLL alone does not change the restored package. To intentionally
update it, choose a new internal package version, update the package project
and mod PackageReference together, then pack/restore and verify the final merge.
Do not install ServerSync.dll as a separate game plugin. Mod version and RPC/config identifiers are unchanged.
