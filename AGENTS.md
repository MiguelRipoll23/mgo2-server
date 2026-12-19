# AGENTS.md

* Each domain owns its own service(s)
* A domain must never interact directly with another domain
* To use another domain’s functionality, call its service
* Keep domain boundaries strict and avoid cross-domain dependencies
* No source file may exceed 400 LOC
* Organize code into focused services, interfaces, utils, types, etc. to keep files below the 400 LOC limit
* Services and utilities must use the service or utils suffix respectively in both the file name and class name
* Do not use abbreviations unless they are extremely common and well-established, such as id, utils, or info
* Do not create additional tests
* The schema is owned by the Entity Framework migrations in `src/Shared/Persistence/Migrations`
* The sibling repo `mgo2-docs` contains the TCP and UDP protocol documentation. The binary is the source of truth. Update the docs if outdated
* During implementations or fixes, always rename the discovered GHidra functions of the binary MGO2.ELF using the provided MCP tools
