# AGENTS.md

* Each domain owns its own service(s).
* A domain must never interact directly with another domain.
* To use another domain’s functionality, call its service.
* Keep domain boundaries strict and avoid cross-domain dependencies.
* No source file may exceed 400 LOC.
* Organize code into focused services, interfaces, utils, types, etc. to keep files below the 400 LOC limit.
* Services and utilities must use the service or utils suffix respectively in both the file name and class name.
* Do not use abbreviations unless they are extremely common and well-established, such as id, utils, or info.

## Tests

* **Test the protocol crypto, encoding and decoding. Nothing else.**
* The codecs are the whole of the suite: the peer-to-peer frame cipher and its tail digest,
  the TCP packet codec, the record framing, and the handshake body — each tested for the
  round trip and for the malformed input it has to refuse.
* Do not add a test for a payload, a handler, a builder's output or a property. Those change
  as the protocol is read further, and each one's byte offsets live in `docs/protocol/`,
  which is where a reader should look.
* Do not test text utilities, chat payloads, or persistence mappings.
* Prefer one test per behaviour over several that re-derive the same fact in other words.
* When a change alters the codecs, update those tests; do not add new ones alongside them.

## Schema

* The schema is owned by the Entity Framework migrations in `src/Shared/Persistence/Migrations`.
* Never create, alter or repair a table at runtime. Change the model and add a migration
  instead, and commit the generated files in the same change.
* **Migrations are never written by hand.** Every migration file comes from
  `dotnet ef migrations add <Name>`, run against the model; do not create one, do not
  scaffold one by copying a neighbour, and do not hand a schema operation into an existing
  one — the two exceptions in the next bullet are the only ones. The model is the only thing
  a schema change is expressed in.

# GHidra

During implementations or fixes, always rename the discovered GHidra functions of the binary MGO2.ELF using the provided MCP tools.
