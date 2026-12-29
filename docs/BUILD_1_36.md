# The 1.36 build — quarantined findings

**Everything in this file describes `dev/ref/MGO2 1.36 (decrypted).elf`, 19,615,992 bytes.**
Nothing in it applies to the release-day disc build, and nothing from the rest of `dev/docs/`
applies here. See `CLAUDE.md`, "There are two tier-1 binaries".

This file exists so that 1.36 work cannot leak into the disc-build documentation by accident. A
disc address used against 1.36 lands in unrelated code and reads as a plausible finding — which is
worse than an obviously wrong one, because nothing about it looks wrong.

## ⚠ THE SUBJECT BINARY IS MODIFIED — read before trusting anything below

**`dev/ref/MGO2 1.36 (decrypted).elf` is not stock 1.36. It was deliberately patched**, per the
operator, *"with the express intent to bypass connections. They may have hardcoded something."*

**The patch is now LOCALISED — see "What the patch is" below.** It is a PRX loader injected into
the CRT startup at VA `0x10494`, and the plugin it loads is **not installed**, so it is inert on this
machine.

*Superseded reasoning, kept because it shows which argument is the weak one:* the download manifest
declares `MGO2.SELF` at exactly **19,615,992** bytes with HMAC-MD5
**`70f524ddfad388a2283139a64c43301d`** while this file hashes differently. That was the original
evidence, and it is the **weaker** of the two available — all 234 manifest entries verified by
`dev/tools/parse_dl_manifest.py` carry flag byte `0x00`, and `MGO2.SELF` is the **sole entry with
flag `0x06`**, so the one entry whose digest semantics are unvalidated is the one that mismatched.
Cite the instruction stream at `0x10494`, not the hash.

**So every finding in this file carries an unresolved question: is it 1.36, or is it the patch?**
Findings in code the patcher did not touch are genuine 1.36; findings inside patched code describe
somebody's modification and would be wrong to record as protocol. Until the patch is localised, read
every claim here as *"observed in this binary"* rather than *"true of 1.36"*.

**There is no stock 1.36 to diff against** — it is not on disk, and the only file of that size is
this one. So the patch has to be found by analysis rather than comparison. Under investigation
2026-08-02.

What has been ruled out already, with a control: a string scan finds **no** hardcoded private-server
endpoint — no `savemgo`, `nomad`, `localhost`, or non-stock hostname — and the IPv4 literals are
near-identical between the two builds (`4.1.2.7` is a compiler artifact, `239.255.255.250` is SSDP
multicast, `172.16.0.0`/`172.31.255.255` are private-range constants). `SYRINGE` is **stock**: it is
the in-game item, sitting among `BANDANA`, `STEALTH`, `S. PLUG` in both builds. So if the patch
redirects anything, it is **code, not strings** — a flipped branch or a NOP, which a string scan
cannot see.

**Confidence note on what is already recorded below.** The host-table finding (12 → 16 records) is
the least likely of these to be patched: it is corroborated by three independent structural facts —
the loop bound, the port-array offset moving 3072 → 4096, and four new indices having live call
sites — and a patcher bypassing connections has no reason to *widen* a table. The login-path
findings are the most exposed, because "bypass connections" points directly at them.

## What the patch is: an injected PRX loader in the CRT startup

**1.36 VA `0x10494`–`0x104FC`** — 108 bytes, 27 instructions, sitting in `__start`'s callee between
the last CRT init call and the call to `main`:

```
0x10494  lis   r3,256 ; ori r3,r3,29909   -> 0x010074D5 = "/dev_hdd0/game/BLUS30109/plugin.sprx"
0x104a4  li    r11,480 ; sc                sys_prx_load_module(path, 0, NULL)
0x104ac  ...                               builds an opt struct: size=40, level=1, entry=-1
0x104d0  li    r11,481 ; sc                sys_prx_start_module(id, 0, &opt)
0x104d8  ld    r11,80(r1) ; cmpdi cr7,r11,-1 ; beq   skip if entry is still the sentinel
0x104e8  lwz r0,0(r9) ; mtctr ; lwz r2,4(r9) ; bctrl   call the PRX entry via its OPD
0x1050c  bl    0x10e28                      main
```

**It loads an arbitrary SPRX off the HDD and calls it before `main`.** That is the whole
mechanism — all behaviour change lives in an external plugin, which is exactly why a string scan
found no hostnames and why no branch was flipped.

Verified independently by the main session: `3c600100 606374d5` at file `0x494` is
`lis r3,256; ori r3,r3,29909`, and `0x010074D5` holds `/dev_hdd0/game/BLUS30109/plugin.sprx`.

**Four independent proofs it is hand-applied, not compiler output:**

1. `sc` with `li r11,480` / `li r11,481` occurs **exactly once each in the entire 1.36 image** and
   **never** in the disc build. Every other PRX operation in either build goes through library stubs.
2. **Absolute `lis`/`ori` string addressing**, where both builds address strings TOC-relative — the
   same function uses `lwz r3,-32732(r2)` four instructions earlier. Sweeping both images for
   `lis`+`ori` pairs resolving into printable strings gives 82 hits in 1.36 and 83 in the disc build
   (the control); **all 165 land mid-string on numeric constants except one** — this, landing on the
   NUL-terminated start of the plugin path.
3. **The string was written over compiler-ident padding and clipped its neighbour.** It abuts an
   ident reading `" (GNU) 4.1.1 (SDK240, ...)"`. **717 idents in this build begin `GCC: (GNU)`;
   exactly one is clipped, and it is the one abutting the injected string.**
4. **Stranded original code.** `0x10530` and `0x10538` have **zero inbound branches** and jump back
   into the middle of the injection. They are the overwritten original's cold-path blocks. The
   function's register-restore epilogue, present in the disc build, is gone — space the patcher
   reclaimed to fit 108 bytes under the size-preserving constraint.

### The plugin is NOT installed, so the patch is inert

There is no `plugin.sprx` anywhere under `dev_hdd0/game/BLUS30109/`. The loader tolerates that —
`opt.entry` is pre-seeded to `-1` and checked before the `bctrl` — so the game proceeds to `main`
normally. **The operator is running a plugin-loader build with the plugin absent**, i.e. whatever the
patch was meant to do is not happening.

**The standing caveat, if that ever changes:** a loaded plugin can hook anything at runtime. If
`plugin.sprx` is ever installed, **no live observation from this client is trustworthy as "1.36
behaviour"** — and nothing in the binary would show it.

### Nothing recorded in this file sits in patched code

The patched regions are `.text 0x10494-0x104FC`, rodata `0x10074D5-0x10074F8`, and data
`0x121E458`. Every address recorded here — `0x8EF324`, `0x289218`, `0xAB35B4`, `0xAC22CC`,
`0x990234`, `0xFDD7B0`, entry `0x11E7368` — is outside all three. **The 16-record host table, the
four commerce slots and the 17-entry string-resource block are genuine 1.36.** No re-labelling
needed.

### The login path is NOT patched

1.36's auth-reply parser at `0xD6ED3C` (found via the `xoris r0,r3,32881` / `cmpwi cr7,r0,2566`
signature) normalized-diffs against the disc build with **every difference accounted for by register
allocation**; no instruction added, removed or flipped. Same for `0xD6FCAC` and `0xD708B4`. So the
login failure below is 1.36's own behaviour, not the patcher's.

## KEEP THE REFERENCE IN SYNC — it drifted once already

`dev/ref/MGO2 1.36 (decrypted).elf` is a **copy**. On 2026-08-02 the operator edited the running
`MGO2.self` at 20:15, after the copy was taken at 19:58, and analysis briefly ran against a stale
image. The 27-byte difference was the content-root string in `.data` at VA `0x121E458`:
`/dev_hdd0/game/BLUS30109/USRDIR/o/` in the copy versus `/dev_bdvd/PS3_GAME/USRDIR/o/` in the
running file.

**Re-copy and re-check the md5 before trusting any 1.36 analysis.** Current, 2026-08-02:

```
e2eae0b9858be277e4ff70c55e507c42  dev/ref/MGO2 1.36 (decrypted).elf   (matches the running MGO2.self)
42dba4a017d3c0bcf681e0bbf874c36a  dev/ref/MGO2 (decrypted).elf        (disc build)
```

That edit did **not** break the `d/testhk` override — the gate exchange succeeded at 20:25, ten
minutes after it — so `d/testhk` is not resolved through that content-root string.

## PARKED — 2026-08-03

**Operator decision, and the evidence supports it: the divergences are structural, not additive.**
The working assumption going in was that 1.36 would mean *filling in* packets — new fields, new
commands, longer records. It is not that. In the five divergences found so far, 1.36 **deletes and
replaces** as often as it adds:

| divergence | shape |
| --- | --- |
| `d/testhk` host table 12 → 16 records | additive |
| login perks 1 integer → 10 | **replaced grammar**, no value valid for both |
| session key | **different key file**, from the patch's own `kit` |
| hub-list entry 99 → 35 bytes | **field deleted** |
| Lobby Select | subtype-5 scan **removed**, two categories added, states renumbered |
| PSN / MGO Shop | **whole subsystem added**, gates login until bypassed |

Three of those five are removals or replacements. That is a different and much larger project than
adding fields, and it is why this is parked rather than pushed through.

**Where it stands.** A 1.36 client currently logs in, reaches Lobby Select and can create games. That
was reached on 2026-08-03 and is a real milestone; it is not a finished port.

**Nothing is lost by parking.** The mapping in this file is permanent, and `ClientVersion` is where
any future divergence goes. The server is back on `1.0` — `MGO2SERVER_CLIENT_VERSION` is blank in
`server.env`, every process logs `clientVersion=1.0`, and `ClientVersionTest` pins the 1.0 row, so
none of the 1.36 work can affect the disc build.

**To resume:** set `MGO2SERVER_CLIENT_VERSION=1.36`, and redo the two client-side steps that are not
server config — a **16-record `d/testhk`** (`dev/tools/testhk_editor.py --skip-psn`) and the PSN skip
bit it sets.

**What a real 1.36 port would still need**, so the cost is on record rather than rediscovered:

1. **The PSN / MGO Shop subsystem served rather than bypassed** — see `BACKLOG.md`. The bypass has a
   known side effect: the client stops sending `np` in the auth POST.
2. **Subtypes 4 (Survival) and 10 (Tournament Registration)**, which 1.36 draws unconditionally in
   Lobby Select and which we serve nothing for.
3. **A sweep of every fixed-size writer against the 1.36 parsers.** The hub entry was found only
   because a live client misbehaved. `GameDetails.FIXED_SIZE = 372`, `HostSettingsReply.SIZE =
   0x15C`, `AutomatchSettingsBlock.RULE_TIMERS` keyed 0..7, and the `0x4902` cap 64 → 128 are the
   named candidates; there is no reason to think they are the only ones.
4. **The post-launch command families** — `0x49xx` team/tournament, `0x4Axx` events, `0x4Exx`
   Survival Match List — which are mapped tier-1 but unserved, and which a 1.36 client can actually
   reach.

**The one thing worth doing before resuming**, because it is cheap and it invalidates nothing else:
point host-table slots 12-15 at the server (`point_at(host, include_commerce=true)`) and read the
probe logs. It is the only way to learn what the MGO Shop actually asks for, and it costs one
`testhk` rebuild.

## Why we have it

Opened 2026-08-02. The operator installed 1.36 and it failed to reach the server; investigating that
turned up the fact that it is a **different build**, not a patched copy.

The strategic reason to care is bigger than that one bug. A large block of this project's mapping is
tier-1 only and carries the note *"cannot reach tier 2, because no available client build exercises
this"*:

- the `0x49xx` team / tournament family,
- the `0x4Axx` tournament and survival event subsystem,
- the `0x4Exx` Survival Match List.

**1.36 is that missing build.** It is the version where the post-launch content is live, so it is
the only route by which those mappings ever become live-confirmable. Mapping is not version-scoped
even though *serving* is — see `CLAUDE.md`, "Map now, build later".

## Established facts

| | |
| --- | --- |
| file | `dev/ref/MGO2 1.36 (decrypted).elf` (gitignored, like the disc build) |
| size | 19,615,992 bytes — 2.2 MB larger than the disc build's 17,373,376 |
| format | **raw decrypted ELF**, magic `\x7fELF`. Not a SELF; the copy on the HDD install is named `MGO2.self` but is not `SCE\0`-wrapped |
| arch | PPC64 big-endian, OS/ABI `0x66`. `objdump` refuses it — use `powerpc64-linux-gnu-objdump -D -b elf64-powerpc` |
| entry | `0x11E7368` |
| text LOAD | file `0x0`–`0x117E348` ↔ VA `0x10000`–`0x118E348` |
| data LOAD | file `0x1180000` ↔ VA `0x1190000` |
| **VA ↔ offset** | **`file offset = VA − 0x10000`**, for *both* LOAD segments — the same convention as the disc build |

**It is not the stock 1.36 either.** The download manifest declares `MGO2.SELF` at exactly
19,615,992 bytes with HMAC-MD5 `70f524dd…`; this file is that size but hashes to `e46930f9…`. Right
size, different content — the signature of in-place byte patching. See `dev/analysis/dl_manifest.txt`
and `dev/tools/parse_dl_manifest.py` for the manifest and the key.

## Address correspondences measured so far

Do not extrapolate from these. They are recorded to show how far apart the builds are, not to
support a mapping between them.

| item | disc build | 1.36 |
| --- | --- | --- |
| `d/testhk` string | VA `0xE0B588` (file `0xDFB588`) | VA `0xFDD7B0` (file `0xFCD7B0`) |

The two binaries differ from **byte 29 onward**; roughly 16 million bytes differ.

## What transfers and what does not

**Transfers:** the VA↔offset convention, PPC64 and OPD handling, the disassembly method, and — as
far as anything has been checked — the protocol shapes themselves. A disc-build finding is a good
*lead about where to look*.

**Does not transfer:** every address. `ADDRESSES.md`, every `.ksy`, `PROTOCOL.md`, `OBSERVED.md`
are all disc-build documents.

**Watch the cached disassembly.** The scratchpad's `mgo2.dis` is the **disc** build. Any 1.36
listing must say so in its filename.

## SOLVED: `0703:00000000` — the host table went from 12 records to 16

**The 1.36 host-address loader reads sixteen records where the disc build reads twelve.** Verified
three ways:

```
disc  0x7F955C:  cmpwi cr7,r27,11    ->  12 records
1.36  0x8EF324:  cmpwi cr7,r27,15    ->  16 records
```

plus 1.36's port accessors sit at **4096** (16 × 256) where the disc build uses 3072 (12 × 256)
(`sth r4,4096(r3)` at 1.36 `0x289218`), and all four new indices have live call sites.

**Why the failure was silent, which is the expensive part.** A 12-record file is consumed through
record 11; the loader then tries record 12, the one-byte read returns 0 at EOF, and it **falls
through to the string-resource table with no diagnostic**. The client dials the real
`mgo2gateus.konamionline.com`, nothing answers, and reports `0703:00000000` — code **zero**, because
nothing rejected it. The fallback is working as designed; it simply is not what an operator wants.

**Fix applied 2026-08-02:** `dev/tools/testhk_editor.py` now writes **16** records. Minimum file is
`16 + 16*3 = 64` bytes, up from 52. **A 16-record file is correct for both builds** — the disc build
reads the first twelve and never looks further — so this is a compatibility fix, not a version
change, and it needs no toggle.

### What the four new slots are

Slots 12-15 are the **PS Store commerce and PSN-update subsystem**, added post-launch. Consumers
(1.36 addresses): 12 returned raw by a getter at `0xAB35B4`; 13 a base URL with `/query.html`
appended, ~10 call sites; 14 formatted `%s?prod=%d` at `0xAC22CC`, whose own stock default in the
binary is `http://127.0.0.1/`; 15 `strncpy(...,511)` then the shared HTTP entry at `0x990234`. The
same string block holds the PSN product ids `UP0101-BLUS30109_00`, `EP0101-BLES00246_00`,
`JP0101-BLJM67001_00`.

**`point_at` leaves 12-15 on loopback by default.** We do not serve those endpoints, and slot 13 is
fetched from about ten call sites — answering it wrongly breaks a session that would otherwise work.
Pass `include_commerce=True` to aim them at the server deliberately, which is a worthwhile
*experiment*: the requests then land in the probe logs and can be mapped.

### Hostnames still come from string resources

Confirmed for 1.36, with a control: `mgo2gate`, `stunna`, `konamionline` and `https://` all return
zero hits in the image, while the same search does find `http://127.0.0.1/`, `.com` ×58 and the PSN
product ids. So `testhk` remains the right mechanism.

One consequence for the fallback route: 1.36's regional string-resource block is **17 entries, not
13** (the loop writes slots 0..15, then reads `base + 16` for the flag word; the disc build reads
`base + 12`). Release-day `scenerio.gcx` would be misread by a 1.36 client, so `HOSTS.md` section 4
does not apply here unless re-derived against the 1.36 patch's own `scenerio.gcx`.

## Version separation: BUILT 2026-08-02. One toggle, `MGO2SERVER_CLIENT_VERSION`.

```
MGO2SERVER_CLIENT_VERSION=1.0     release-day disc build. THE DEFAULT, what v1 targets.
MGO2SERVER_CLIENT_VERSION=1.36    the patch build.
```

Unset or blank means `1.0`, so a deployment that has never heard of the toggle cannot serve a later
build by accident. Anything else refuses to start, naming both alternatives and echoing the bad
value. Every process logs its resolved version at startup (`Config[... clientVersion=1.36]`), so
which build a container serves is visible rather than inferred.

**`src/main/java/mgo2server/common/ClientVersion.java` is the complete list of what differs.** Every
version-specific value is a column on that enum:

| | `1.0` | `1.36` |
| --- | --- | --- |
| login reply, third field | `1000000` — one integer | ten integers, nine underscores |
| session key resource | `crypto/session.key` | `crypto/session_136.key` |
| session IV | `b0781d5365e3910e` | `35d5c38ed0110ea8` |

**Adding a divergence means adding a column**, which cannot be done without answering *"what does
1.0 do?"*. That is the anti-contamination mechanism, not a convention.

### It replaced two ad-hoc variables, and the hazard was real

`MGO2SERVER_LOGIN_PERKS` and `MGO2SERVER_SESSION_KIT` were `System.getenv` reads on `static final`
fields — frozen at class load, unreachable from a test. `SessionFieldTest` and
`AuthWebControllerTest` pin capture-proven **1.0** vectors while reading those same statics, and
`server.env` set both to their 1.36 values. **Those tests would have failed the moment `server.env`
reached Maven's environment**; they passed only because it is consumed by `compose.yaml` and never
by `mvn`. Nothing enforced the separation.

There was contamination inside the suite too:
`AuthWebControllerTest.underscoreJoinedPerksWouldBeRejected()` asserted the underscore form is
invalid — true for 1.0, and exactly what 1.36 requires.

### The guards

- **Default safety** — an empty environment yields `1.0`.
- **`ClientVersionTest` pins the `1.0` row literal by literal**, so a change made "for 1.36" that
  touches 1.0 fails here rather than becoming a wrong byte on the wire weeks later. It also pins the
  1.36 row, asserts no two versions share a divergent value, and checks both key resources ship.
- **A source scan** fails if any file under `src/main/java` reads either retired variable again. It
  matches `getenv("...")` rather than the bare name — the first version matched the name and
  immediately failed on `SessionField`'s own comment explaining why the variable is gone, which is
  exactly the note a future reader needs.
- **`SessionFieldTest` and `AuthWebControllerTest` now name their version explicitly**, so the pins
  hold regardless of configuration. `SessionFieldTest` gained the 1.36 vector proven today
  (`f5a0880bc3a40336` -> `8dde80bae7eac2753b7c89139395cb21`) and an assertion that the two builds
  derive *different* fields from the same token.

**Verified:** `mvn verify` is green at 249 unit / 241 integration, and **green again with
`MGO2SERVER_CLIENT_VERSION=1.36` plus both retired variables exported** — an environment that would
have broken the old suite. That run is the contamination check and is worth repeating by hand after
any 1.36 work.

### What this does not cover

The two divergences still unmapped — "can't create a game" and "lobbies look slightly different" on
1.36. The toggle is where their fix goes; it does not fix them. Candidate sites already identified:
`GameDetails.FIXED_SIZE = 372` with its assert, `HostSettingsReply.SIZE = 0x15C`, and
`AutomatchSettingsBlock.RULE_TIMERS` keyed 0..7 only. Also banked from the ELF: 1.36's lobby-list
capacity is **32 -> 100** and its containing struct grew 104 bytes, though the server enforces no cap
today.

## SOLVED: login stops at dialog 0x5012 — a 1.36-only PSN entitlement gate

**The server cannot fix this, because the failing step never reaches the server.**

`FFFFFE03` is **not** a signed −509. It is a **packed pair** built at 1.36 `0xAC350C`:
`code = (status << 8) | phase`. Low byte `0x03` = phase 3; `status << 8 = 0xFFFFFE00` so
**status = −2**. (`-509` appears nowhere in the 1.36 image; the disc build has three
`subfic ...,-509` and 1.36 has zero, which is the control that the sweep works.) Dialog `0x5012` =
20498 is written by exactly one instruction image-wide, 1.36 `0xAC2F50`, and **does not exist in the
disc build at all**.

The state machine at 1.36 `0xAC2DA8` spawns a worker thread named **`psnupdatesvr`**
(`0xEA8B68`) which queries PSN/NP for entitlement to the region's product id —
`UP0101-BLUS30109_00` for BLUS30109. On RPCS3 with no real entitlement the lookup returns **zero
entries** (`0xEA9090` / `0xEA9164`), the worker stores **−2** at `0xEA8C7C`, and the poller raises
the dialog.

The surrounding string block is **entirely absent from the disc build**: `MGOSHOP_TITLE`,
`BUY_KAKUNIN_DOC`, `NO_BUY_DOC`, `JPY`/`USD`/`EUR`, `psnprodlist`, `/ticket.html`, `/rest.html`,
`psnid`, and the three PSN product ids. This is **the MGO Shop**, added post-launch.

### The way out is a switch we already had and did not understand

The worker tests one bit before doing any work:

```
0xEA8BC0  rlwinm r0,r0,0,30,30    extract bit 0x2 of the host-table flag word (0x0187FF9C)
0xEA8BC4  cmpwi  cr7,r0,0
0xEA8BC8  beq    cr7,0xEA8FC0     CLEAR -> do the PSN work
0xEA8BCC  li     r0,0             SET   -> return status 0, skip entirely
```

and that bit is set by **`d/testhk` header byte 0, bit 1**:

```
0x8EF358  ori    r0,r0,2
```

`testhk_editor.py` has carried that bit since it was written, labelled **"effect unknown"**. It is
now `--skip-psn`, and its effect is documented on the `flag_bit1` field. No effect has been
established for it on the disc build.

### The lobby-list hypothesis was WRONG, and the control matters

1.36's `0x2003` parser (`0xF02058`) is instruction-for-identical to the disc build's (`0xD362B0`)
apart from **two immediates**: the list struct offset `1872 -> 1976`, and the entry-count bound
**`31 -> 99`**, i.e. capacity **32 -> 100**. Record layout, field offsets, the 52-byte stride and the
`memset` are byte-identical. Our 322 bytes / 7 entries at 46 bytes each is well inside both. The
gate exchange completes normally and the client's `0x0003` is an ordinary disconnect, not a
rejection.

**Banked for a version toggle:** lobby-list capacity 32 -> 100, containing struct +104 bytes.

## SOLVED: the hub-list entry is 35 bytes on 1.36, 99 on 1.0

**Games can be created on 1.36 as of 2026-08-03.** This was the last blocker.

### The difference

1.36's `0x4902` parser does **not** read the 64-byte per-lobby text block that the disc build reads
straight after the 16-byte name.

```
disc 0xD47E18 : ... u16 lobbyId, raw16 name, raw64 TEXT, u32 open, u32 close, u8   -> 99 bytes
1.36 0xF15B30 : ... u16 lobbyId, raw16 name,             u32 open, u32 close, u8   -> 35 bytes
```

Verified by instruction count rather than by eye: the disc parser contains exactly **one**
`li r5,64` (at `0xD48034`, feeding the raw-copy primitive at `0xD48038`); 1.36's parser contains
**zero** — its only raw copies are `li r5,1` and `li r5,16`, and the read following the name is
already the u32 open time.

**It is coherent, not arbitrary.** The text block had exactly one consumer in the disc build, the
subtype-5 branch at `0x890504`. **1.36 deleted the subtype-5 scan entirely.** The field's only
reader went away and the field went with it.

### Why it presented so strangely

Sending the wrong length **does not error**. The readers bound-check the 1024-byte receive buffer,
not the payload length, so a misaligned entry is never rejected — it silently shifts everything
after it. With our five 99-byte entries in a 495-byte payload, a 1.36 client read at 35-byte stride
and believed it had **15** entries. The observed Lobby Select, every row explained:

| observed | cause |
| --- | --- |
| Automatching works, shows SNAKE | entry 0's first 26 bytes coincide between the two layouts |
| **Free Battle present but dead** | a phantom entry's subtype byte landed on a trailing `is_open = 1`, so the row was emitted; its `lobbyId` fell **past the payload end**, the gate lookup failed, and the sub-list bounced silently |
| **no Training row at all** | nothing in the misparse carried subtype 7 or 8 |
| Survival, Tournament Registration | 1.36 emits these two **unconditionally**; they latch subtypes 4 and 10, which v1 does not serve |

That last pair is not a bug and needs no fix — see the row table below.

### The fix

`ClientVersion.hubEntryTextLength()`: **64** on 1.0, **0** on 1.36. `HubGameController` derives its
entry size from it. A value, not a branch — no `if` was needed.

### Two lessons worth more than the fix

**"I diffed them and they are identical" is a claim, not a fact.** The first investigation reported
these parsers instruction-identical and was wrong; the error was transcribing the disc build's
64-byte read into the 1.36 column. It was caught only because the operator's screen contradicted the
model — the missing Training row could not be explained by the accepted theory. A static reading
that survives only until someone looks at the client is not yet evidence.

**The reference servers were RIGHT.** `mgo2_cmd_4902_s2c.ksy` records that "both reference servers
write 35 bytes … omits a 64-byte text block" and treats it as their error. They target 1.36-era
clients, where 35 is correct. This is the **second** case in one session where "upstream is wrong"
resolved to "upstream targets a different build" — the login perks field was the first.
`CLAUDE.md`'s warning that faithful copying of an inapplicable source looks exactly like diligence
now has an inverse: **an inherited value that looks wrong may be right for a build we do not serve.**

### 1.36 Lobby Select, for reference

Four scans where the disc build has six emitters, and **two rows drawn unconditionally**:

| pos | 1.36 emitter | latched subtype | condition |
| --- | --- | ---: | --- |
| 1 | `0x98ED38` | 2 Automatching | scan |
| 2 | `0x98ECC4` | 1 Free Battle | scan |
| 3 | `0x98EC50` | 7 Training (7/8 grouped) | scan |
| 4 | `0x98E924` | **4 Survival** | **always** |
| 5 | `0x98E99C` | **10 Tournament Registration** | **always** |
| 6 | `0x98EBDC` | 3 | scan |

Rows 4 and 5 render "INFORMATION" against our data because we serve neither subtype. Correct for v1.
**Subtype 10 does not exist in the disc build at all** — `LOBBIES.md`'s "does not exist in this
build" is true of the disc and false of 1.36.

Other 1.36-only values banked here: hub entry cap **64 → 128**, sub-list cap **30 → 100**, hub array
base `ctx+0xB790` → **`ctx+0x1EA38`**, completion event **56 → 60**, Lobby Select states
**37/38/40 → 48/49/51**, latched-subtype byte **`+0x294` → `+0x2B4`**. The `0x2003` gate record is
**46 bytes with a 52-byte struct stride in both builds** — only its cap differs, 32 → 100.

### A correction owed to the disc-build docs

`LOBBIES.md` and `HubGameController` both say no call site reads hub entry offset 7, the flags byte.
That remains true of the disc build and of the Lobby Select path in both, but **1.36 `0x97C79C`
reads bits `0x10` and `0x08`** of the reversed byte, from four sites on a different screen. First
evidence in either image that the byte is read at all.

## SOLVED: the personal-stats burst was still the disc build's layout

**Found 2026-09-21 from a live report: the personal-data screen showed an empty comment and a
figure where the stored total belongs.** The connect burst's `0x4101` had already been fixed for
1.36 — `CharacterInfoPayloadBuilder` walks 64 identifiers per grid and says so. The three packets
of the `0x4102` burst had not, and all three were the disc build's shape.

### Method and parser addresses

```
0x4103  0xf0b590   dispatcher stub 0xf052b8
0x4105  0xf0b110   dispatcher stub 0xf052c8
0x4107  0xf0a5b4   dispatcher stub 0xf052d8
```

The field maps were read out of each parser by pairing every `addi r4,rX,imm` with the stream read
that follows it and summing sizes in program order, with loop trip counts folded in. The stream
primitives are the disc build's at the same addresses — `0xf2e20c`/`0xf2e280` u32, `0xf2e134` u8,
`0xf2e1bc` u16, `0xf2e5c0` memcpy — so `tools/mgo2_disasm.py` and a small pairing script are the
whole method. The tool defaults point at `docs/MGO2.ELF`, which this checkout does not have; the
image is `MGO2.ELF` at the repository root.

### `0x4103` — the header is 909 bytes, 256 more than the disc build's 648

The two relation grids hold **64** identifiers each, not 32:

```
1.36  0xf0b770  cmpdi cr6,r29,0x40   friend grid   (0xf0b7a8 is the blocked grid)
1.36  0xf0b7cc  addi  r4,r31,0x4179  the byte between the grids and the clan record
```

Everything between the grids and the end of the packet keeps its size and its order, so every disc
offset below them is the 1.36 offset **plus 256**, and the packet reads five bytes past the disc
build's last field: a word at 904 and the feature byte at 908, the latter handed to the same
splitter `0xf06450` the `0x4101` feature byte goes through.

| field | disc | 1.36 |
| --- | ---: | ---: |
| comment (128 bytes) | 413 | **669** |
| worn title | 541 | 797 |
| title mask (rating entry 3) | 563 | 819 |
| host rating num/den | 571/575 | 827/831 |
| instructor name | 591 | 847 |
| medal bitfield (16 bytes) | 615 | 871 |
| clan emblem flag | 631 | 887 |
| instructor score num/den | 632/636 | 888/892 |
| saved instructor | 640 | 896 |
| grade points | 644 | 900 |
| new word / feature byte | — | 904 / 908 |
| **packet size** | 648 | **909** |

### `0x4105` — the grid is twelve rows per packet, not eight

The parser clears both pages first (`memset(r28+0x238, 0, 0x1440)` — two pages of eighteen rows of
eighteen u32) and then walks eighteen row slots, stepping over six of them:

```
0xf0b1f0  cmpwi cr7,r27,8    0xf0b1f8  cmpwi cr7,r27,9
0xf0b200  cmpwi cr7,r27,10   0xf0b208  cmpwi cr7,r27,11
0xf0b210  cmpwi cr7,r27,13   0xf0b1e8  cmpwi cr7,r27,14
0xf0b538  addi r27,r27,1  ;  cmpwi cr7,r27,0x11  ;  ble
```

so the wire order is **0,1,2,3,4,5,6,7,12,15,16,17** — twelve rows of eighteen u32 after the two
header words, 872 bytes. A row slot is the rule number (`mulli r29,r27,0x48` at `0xf0b220`), so the
slots are DM, TDM, RES, CAP, SNE, BASE, BOMB, TSNE, SDM (12), SCAP (15), RACE (16); the detail page
`0xa4c278` reads the time cell of each under its own "Total Time Playing ..." label.

The summary row the player-details card reads is **slot 17, wire row 11**: the card loads
`profile+0x734` (`0xab7624`, "TOTAL REWARD") and `profile+0x744` (`0xab76a4`, "PLAY TIME"), which are
columns 13 and 17 of slot 17. The disc build had it at slot 11, its eighth row on the wire; that
position is Team Sneaking here.

### `0x4107` — the tail is 82 slots per record, not 73

`cmpwi cr7,r9,1` at `0xf0afec`, against a counter incremented at `0xf0b068`, bounds the record loop
at two, and **82** u32 reads sit inside it; the parser's whole body is that unrolled run. Records sit
`0x14C` apart in the client struct and the packet is `4 + 2 x 328 = **660**` bytes. Slots 1..73 keep
the disc build's positions, so the three named slots this server fills (36 soldiers trained, 46/47/48
training/instructor/student seconds) are unaffected; the nine new slots are served zero.

### Why it presented as a wrong value rather than a wrong layout

The parser abandons the packet at the first short read (`li r9,-0x47`, the error exit at `0xf0c104`),
and a 648-byte header hits one inside the five-slot skill-experience grid — 664 of the 909 bytes it
wants. Every field above it is already stored, so the screen came up populated and only what sits
below was wrong: an empty comment and a zero where the stored total belongs. The grid and tail
packets failed the same way, which is why the values the burst carries read as zero rather than as a
shifted field. **A short payload here is not a hole; it moves every field below the shortfall.**

### The guard

`PersonalStatisticsPayloadBuilder` now asserts each of the three sizes and pins the offsets in tests
(`PersonalStatisticsHeaderTests`, `PersonalStatisticsTitleTests`, `PersonalStatisticsSummaryRowTests`),
so the disc and 1.36 shapes cannot be mixed silently again.

## SOLVED: the friend/blocked roster entry is 43 bytes on 1.36, 59 on 1.0

**Found 2026-09-23 from a live report: adding a friend put a blank row under them in the
Friend List, and selecting a row in the Black List raised dialog 4150 (`0x1036`), *"Unable to
acquire character information."***

### The difference

1.36's `0x4582` parser does **not** read the 16-byte lobby name that the disc build's record
carries between `lobby_id` and `game_id`. It is the same deletion the hub-list entry suffered
(99 -> 35, above) and for the same kind of reason: the field's reader went away.

```
disc 0xD467C0 : u32 id, 16B name, u16 lobby_id, 16B lobby_name, u32 game_id, 16B game_name, u8  -> 59
1.36 0xF14570 : u32 id, 16B name, u16 lobby_id,                u32 game_id, 16B game_name, u8  -> 43
```

Read the same way as `0x4103`/`0x4105`/`0x4107` above, by pairing every `addi r4,rX,imm` with
the stream read that follows it. The struct destinations are the proof it is the same record
minus one field, not a different record: the disc build writes `0/4/22/24/44/48/65` and 1.36
writes `0/4/22/44/48/65` — the `0x18` slot (`lobby_name`) is simply left as the `memset` left
it. The remaining six land on the same slots, in the same order.

**`0xF14570` is the only instruction in the whole image that compares against `0x4582`**, so the
parser is not in doubt. The two neighbours did NOT change and were checked rather than assumed:
the search `0xF13CD0` still reads all seven fields (59 bytes, cap `0x63` -> 100) and the clan
roster `0xF28AB4` still reads its five-field tail after the 29-byte header (68 bytes).

### The cap also doubled

The count check before the store is `cmpwi 0x3f` at `0xF1467C` (64 rows) where the disc build
uses `cmpwi 31` (32). That is not a coincidence and does not need its own toggle: 1.36's connect
burst already carries **64** identifiers in each of the friend and blocked grids — the same 64
`CharacterInfoPayloadBuilder.MaximumListIdentifiers` was corrected to for 1.36 on 2026-09-21 —
so the roster table has one row per grid slot in both builds. A friend count the grid can hold,
the roster can now show.

### Why it presented as a blank row and a bogus error

This is the hub-entry failure mode again, and it is worth stating in one place because it is the
recurring shape of every one of these divergences: **the record loop bounds against the
1024-byte receive buffer, never against the payload length** (`0xf2e458`'s test is the loop
test; the field reads check `cursor + n > 0x400`). So a wrong width never errors — it shifts.

With our one 59-byte record in a 59-byte payload, the 43-byte loop read:

| row | bytes | result |
| --- | --- | --- |
| 1 | 0..42 | the real friend: `id`, `name` and `lobby_id` all coincide, because `lobby_id` is at wire 20 in both layouts |
| 2 | 43..58 (16 bytes) + 59..71 (**zeroes past the payload**) | `id` 0, empty `name` — **the blank row** |

`id` 0 is also why the error follows the row: the row-occupied test refuses with dialog `0x1036`
when a row's `chara_id` or `name` is zero, and the refusal is local — no `0x4220` is sent, which
is why the bug report's log shows a request for the real player and none for the row that
raised the dialog.

The fix is a value on our side: `CharacterLocationWriter.WriteRoster` for the friends/blocked
roster, `Write` for the search and the clan roster, and the roster cap 32 -> 64. `0x4582` now
sends 43-byte records and the roster draws exactly the friends it holds.

## SOLVED: the player-details card is 207 bytes and its clan was one byte out

**Found 2026-09-23, in the same pass as the roster row above: the card's clan could not render,
and the cause was a comment field one byte short.** Each of these divergences keeps arriving as
*"a value is wrong"* rather than *"a layout is wrong"*, because a misaligned field still lands
somewhere plausible.

### The layout

1.36's reply is `0xf0a2ec`. Read by pairing every `addi r4,rX,imm` with the stream read after it:

| wire | size | field | parser destination |
| ---: | ---: | --- | --- |
| `0x00` | 4 | result code | stack; nonzero skips every field and ends the transaction |
| `0x04` | 4 | character id | block `+0x000` |
| `0x08` | 16 | name | block `+0x004` |
| `0x18` | 4 | experience | block `+0x220` |
| `0x1c` | 1 | privilege nibble | block `+0x4178` |
| `0x1d` | 1 | beginner flag | block `+0x4179` |
| `0x1e` | 4 | total rewards | block `+0x734` |
| `0x22` | 4 | play time | block `+0x744` |
| `0x26` | 1 | worn title | block `+0x2705` |
| `0x27` | 128 | comment | block `+0x2684` |
| `0xa7` | 4 | clan id | block `+0x2300` |
| `0xab` | 16 | clan name | block `+0x2304` |
| `0xbb` | 1 | clan state | block `+0x2315` |
| `0xbc` | 4 | host-rating numerator | block `+0x4128` |
| `0xc0` | 4 | host-rating denominator | block `+0x412c` |
| `0xc4` | 1 | clan emblem flag | block `+0x2338` |
| `0xc5` | 4 | grade points | block `+0x224` |
| `0xc9` | 4 | **1.36 only** | block `+0x4180`: a flag word; one bit (`0x00000800`) draws a mark on the card |
| `0xcd` | 1 | **1.36 only** | block `+0x2640`: gender, which chooses the card's picture |
| `0xce` | 1 | **1.36 only** — the feature byte | `0xf06450`, the same splitter `0x4101`'s feature byte uses |

**Everything through `0xc8` is the disc build's layout at the same offsets**, field for field, so
this is not a replaced grammar: 1.36 appends six bytes. The disc build's packet is 201, this one
is **207**, and the size wants pinning — the parser abandons the record at the first read past its
end (`li r9,-0x47`), so a 201-byte payload here leaves the screen unusable rather than half-filled.

### The server's bug

The card wrote its comment as **127** bytes, so every field after it was read one byte early. The
clan is what made that visible: the triple sits at `0xa7` / `0xab` / `0xbb`, and with the shift the
client read a clan id assembled out of the tail of the comment, a name one byte on, and a state
from an unrelated word. **A clan id is not decoration — every reader of the triple tests it first
and treats zero as "no clan", so an invented one is looked up and fails while the real clan sits
one byte away, unread.** The two fields the disc build appends were also served as `0x0F00` and
`0x0100` rather than zero, which is a guess in a field with no known consumer.

The card now builds from `CharacterCardPayloadBuilder`, which pins `Size = 207` and the field map,
and `CharacterCardPayloadTests` holds each offset — including a full-length comment, which is the
regression the shift came from, and an experience above 65535, which the old two-half write
truncated.

## SOLVED: `0x4348` is the team-creation card, not a host pass

The disc build's notes leave `0x4348` unidentified and record its sender as dead code, so the only
name it ever had came from the reference server — *host pass*, tier 4 and unadopted there, and
contradicted by the reply parser, which reads a 16-byte name and a 128-byte comment rather than a
host-transfer acknowledgement (`PACKETS_NOT_OBSERVED.md`, `dev/proto/outbound/mgo2_cmd_4349_s2c.ksy`).

**On 1.36 the sender is live, and it is not in the room code.** Scanning every `li r4,<id>` in the
image gives one sender per command across `0x43xx`–`0x4Fxx`, and `0x4348` has exactly one:

| | |
| --- | --- |
| wrapper | `0xF18688`, its `li r4,0x4348` at `0xF186F0` |
| request body | **empty** — no field write sits between the identifier and the send, where a request that carries one has its writes there (`0x49B0`'s wrapper at `0xF182AC` writes two words) |
| only caller | `0x9A373C`, a menu action of the dispatcher at `0x9A31C8` |
| wrappers beside it | `0x49B0`, `0x4984`, `0x4980`, `0x4914`, `0x49D0`, `0x49A0` |

Those wrappers are one bank, `0xF182AC`–`0xF18998`, and every one of them is a team or event
request. The room requests (`0x4300`, `0x4316`, `0x4320`, `0x4340`–`0x4346`, `0x4380`, `0x4390`,
`0x43a0`) are a different bank, `0xF0E2xx`–`0xF12xxx` — where a host-transfer command would sit, and
where no `0x4348` sender exists.

**The reply is a card.** `0x4349` is dispatched at `0xF04AB0` to the parser `0xF1DDD4`, which clears
`0x2F0` bytes and reads a `result`, then — only while that result is zero — a 16-byte name, a
128-byte comment and a flag byte. The shape is the disc build's shape, and it makes a nonzero result
a complete reply rather than a truncated one.

One consequence is on the server's side. `0x4348`/`0x4349` are **one command**, so exactly one
handler can serve them; the event domain's reading of it and the room domain's *host pass* name were
both registered, and the registry's refusal to hold two handlers for one identifier stopped every
gameplay lobby at startup. The room host hand-off is `0x43a0` (`PassRoundHandler`), live-confirmed
2026-07-22, and it was never this identifier.

## `0x4320`'s third field names the mode the join is for

**Read 2026-09-29 from this image.** The room-request bank `0xF0E2xx`–`0xF12xxx` holds the join
sender at `0xF1203C`, with its `li r4,0x4320` at `0xF121A0`, and the request is the disc build's
shape: **u32 game id + char[16] password + u8 mode**, 21 bytes.

| stage | site |
| --- | --- |
| begin | `bl 0xF2E540` at `0xF12194` |
| command id | `li r4,0x4320` then `bl 0xF2E4E8` |
| game id | the caller's 2nd argument, spilled to `r1+0x5c8` at `0xF12064` and written by `bl 0xF2DF64` |
| password | a 17-byte staging buffer at `r1+0x538`, zeroed at `0xF120F8`-`0xF12104` and copied by `bl 0xF9DCA0` at `0xF12110` only when the argument is non-null; its length is pre-checked to **3..16** (`bl 0xF9DDE8`, `cmplwi r3,2` / `cmplwi r3,0x10`) |
| mode | one byte at `r1+0x530`, written by `bl 0xF2DE14` at `0xF121D8` |
| seal, send | `bl 0xF2DDD0`, `bl 0xF2E6CC` at `0xF12200` |

**Where the mode byte comes from, in order:**

1. **`1`** — `li r0,1` / `stb r0,0x530(r1)` at `0xF12118`, so Free Battle is the default;
2. the **latched subtype**, read as `lbz r0,0x294(r3)` / `stb r0,0x530(r1)` at `0xF12148`-`0xF1214C`,
   when `bl 0xF1719C` and `bl 0xF17308` both return non-null — the same latched byte the Lobby Select
   emitters above write;
3. the caller's **4th argument**, low byte, and only while it is one of **1, 2, 7, 8 or 9**
   (`cmpwi` chain at `0xF12150`-`0xF12178`); when it is, the same byte is also latched into
   `ctx+0x28D80` (`0xF12180`-`0xF12188`).

**A correction owed to the disc-build doc.** `dev/proto/inbound/mgo2_cmd_4320_c2s.ksy` records that
argument's accepted set as {1, 2, 7, 8}. Here it is **{1, 2, 7, 8, 9}** — `cmpwi r0,9` at `0xF12174` is
the fifth test. The rest of the ksy's reading survives, including the part that matters most: the
value sent is not confined to that set, because the latched branch copies whatever the latch holds.

**Server consequence.** The byte is the mode the join is for, which is how the reference server reads
it. Our `JoinGameHandler` refuses a mismatch now, with result code 3, rather than accepting any room a
client can name. A request that stops before the byte claims no mode, and a room created before the
mode column existed cannot be asked for its own, so neither is refused on this rule.

## `team_state` is one literal in 1.36 — `== 9` — and nothing else

**Read 2026-10-12 from this image.** The team record's event-participation byte (`team+0x04`; the
record is `ctx+0x22A08`, returned by the getter `0xF17308` whose `+0x294` is the lobby subtype the
`0x4320` section above already reads) has **eleven writers, every one of them a wire writer, and
four readers — and every reader compares one literal, 9.**

| channel | site |
| --- | --- |
| the getter | `0xF17308` — `addis r3,r3,2` / `addi r0,r3,0x2a08`, zero when `ctx` is null |
| writers, the `0x4A` block | `0xF20474` · `0xF206CC` · `0xF20CF8` · `0xF215F0` · `0xF21B80` · `0xF221A8` · `0xF22784` |
| writers, the `0x4E` block | `0xF2C244` (`0x4e20`) · `0xF2B0BC` · `0xF2B2DC` · `0xF2B4EC` |
| readers, all `== 9` | `0x9DE81C` · `0x9DE910` (roster walk: `li r0,8`, stride `0x20` from the record) · `0x9FAFF0` · `0xA01180` (both branch past the action) |

**Method, so the negative is checkable rather than asserted.** The getter was found from the `0x4E20`
parser (`0xF2C144`), which stores its payload's fourth field there — `addi r4,r25,4` then `bl 0xF2E134`
at `0xF2C244`, after the six-byte key validator `0xF17340` and the `event_id` compare that aborts
with `-1106`. Both directions were then swept: every one of the **80** `bl 0xF17308` sites was walked
for an `lbz rN,4(team)` and a compare on the loaded register, and, independently, every
`lbz rN,4(rM)` in the image whose value is compared against a literal ≤ 32 (**212** sites) was
checked for a getter call or a cached context in the preceding `0x60` bytes. Both sweeps return the
same four sites, and no site anywhere compares this byte against 1, 2, 4, 5 or a range.

The eleven writers are the same eleven commands the disc build lists, one parser each; a twelfth
site, `0x9DBF8C`, hands `team+4` to a screen through the cached-context channel (`lwz r3,0x60(ctx)`
before the getter, which is what `ADDRESSES.md` calls "the pointer cached at screen+108").

**What this costs us.** `team_state` is not an enum to walk in 1.36 — it is a flag: **9 or not-9**.
A team must therefore never be told it is 9 unless it really is being formed automatically, and no
packet that echoes the team row back (the snapshot's state byte, the team-info replies, the list
rows) may carry it: a pair announced while the client holds 9 is stranded on the formation screen.
That is exactly what our server did, because it had chosen 9 as its own "waiting for an opponent"
marker. It is now 4 (`EventConstants.TeamEnteredState`) and the auto-formation byte has its own
constant, `TeamAutoFormationState`.

**A disc-build finding that does not transfer.** `dev/proto/outbound/mgo2_cmd_4e20_s2c.ksy` records
that `5` is what makes the "Join Game" row exist and that `<= 2` / `> 2` selects the standby status
line. **Neither reader exists on this byte in this image** — there is no `== 5` and no range compare
on `team+0x04` anywhere in 1.36. Those two are disc-build behaviours, and a 1.36 session must not be
diagnosed from them.

## The host's stat reports: when they go, what they carry, and what they skip

Traced 2026-12-03 in the Ghidra project's `MGO2.ELF` (this build). It is why the dedicated
gameplay server writes a player's round at round close and at a mid-round departure, and what
it still cannot write. The patched PRX loader at `0x10494` is nowhere near any of it.

### The dispatcher and its four kinds

`StatReport_RequestForSlot` (`0x27D258`, `(slot, kind)`) runs one report object per kind,
one slot at a time (the busy slot is held at `+0x13c`/`+0x144`/`+0x14c`). Each object's vtable
is `{start, poll, mask}`; `StatReport_InitReporters` (`0x27D190`) installs them from TOC
`0x11AE444 - 0x7fe4/-0x7fe0/-0x7fdc` (`0x1191C28`, `0x1191C08`, `0x1191BE8`) for an online
session, and a no-op table otherwise.

| kind | start | sends |
| --- | --- | --- |
| 0 | `StatReport_SendRoundReportForSlot` `0x27C7A8` | `0x4390` through `Lobby_SendHostUpdateStats_0x4390` `0xF0FA08` |
| 1 | `0x27C1F0` | `0x43a4` (skill experience, builder `0xF0F108`) and a P2P record (`08`) naming level-ups |
| 2 | inline in `0x27D258` | a network call keyed by the slot's `0x114` word, once per entry (flag `0x10000`) |
| 3 | `0x27BE98` | `0x43a2` (weapon tallies, builder `0xF0F288`) |

Kinds 0, 1 and 3 refuse a slot whose entry carries flag `0x200`, and run only when the
session option word (`*(instance)+0xbcc`, the run opener's `handleParameter`) has bit `2`.

### When: round end, and a player's teardown

* **Round end.** `Match_RoundEnd_ReportAllInGameSlots` (`0x783790`) walks the 24 slots and,
  for every entry in state `0x216`, requests kinds 0, 1, 2 and 3 in turn; the match does not
  advance until every slot is through. It runs after the round-result commit below.
* **Teardown.** `P2P_RemovePlayerEntry` moves an entry that had published a record (flag
  `0x20`) to state `0x204`, whether the player left (`0x400` → `0x217`) or went quiet for
  30 s (`0x1000`). `P2P_ChannelEntry_Tick` (`0x276078`) then requests kind 0 for it when the
  entry has flag `4`, before state `0x205` releases it.

### What: deltas against a baseline

Kind 0 reads the slot's live counters (state `0x1a`, `0x7c` bytes) and its baseline (`0x96`),
sends the difference, then writes live over baseline. A report is therefore "since the last
report"; a teardown report followed by the round-end one never counts a counter twice. The
experience word at payload `0x27` is **not** a delta: it is state `0x12c`, read absolute.

### The round-result commit and the unranked rules

`0x7A8248` is the host's round-result commit. Under rules 9 (training), 10 (officer
training), 11 (clan room) and 13 (Interval) — the mask `1 << rule & 0x2e00` — or with bit 21
of the room's switch word (state block 0, `+0x4c`) set, or in a flagged event game, it copies
every in-game player's live counters over the baseline and zeroes `0x121`/`0x122`/`0x124`:
those rounds report zeros. Otherwise it updates the round counters and runs the rating pass.

### Experience is the host's rating pass

`0x75EE70` (and its sibling `0x75E1A8`) is the only writer of state `0x12c` and `0x12e` in
play, and runs on the host only, under the same unranked gate. Every player is ranked by
`0x7605c8`; for each pair it finds both players' level brackets in a 64-entry threshold table,
weights the rank difference by a logistic `pow()` term, accumulates a float per player, scales
it by `1 / (players − 1)`, and clamps the result to `[0, 0xffff]` without letting a player drop
below the floor of their current bracket. The new values are written to `0x12c`/`0x12e`, and
the `0x12c` deltas go to every client as operation `0x13` (`P2P_PublishOpcode13` `0x7540f8`:
a `u32` slot mask, then one `u16` per set bit), which a client only stores for display
(`P2P_HandleQueuedOpcode13` → `0x75DEB8`). A joiner's `0x12c` starts as byte 0 of its own
player record (`P2P_PublishPlayerRecord`).

`MatchRatingService` runs this pass here as a round closes, sends operation `0x13` ahead of the
result and the new experience as scoreboard bit 158, which is what the level in the next
briefing is drawn from. Checked against one captured round (`round-set-when-joined`): the
thirteen changes come out equal or one point off.

**Event rooms are rated.** The "flagged event game" of the gate is an event record whose byte
`+0x08`, the lobby subtype (`0x43F1` payload `0x08`), is 1, free battle. Survival and Tournament
records carry 4 and 3 (or 5), so their rounds are rated, here too.

**`0x12e` is the grade points.** It starts from the last fields of `0x4101`/`0x4129` (session
`+0x15934`, the experience is `+0x15930`), moves by the same sums from its own levels, and goes
back to the server as the `u32` at `0x4390` + `0xB3`. Its entry in the player block's field table
(`0x122A3DC`) has no publish flag, where `0x12c` has `0x25`, so no client is sent it; the captures
write bit 158 and never 159. The HUD reads it and drops it (`P2P_GetSlotLevel`, `0xB175A0`). This
server's grade points are the experience, so both ratings are one number and it keeps one.

### Skill experience is the host's too

`0x75CFB8(skill, slot)` adds one use to the slot's skill experience (state `0x152`, 128
`u16`s; level is `value >> 13`, at most 3, against a per-skill threshold table), under the
same unranked gate. It has 28 callers, all small virtual event handlers in `0x74A420`..
`0x7531BC` that the host runs as it processes a player's action. A joiner's `0x152` starts
from its player record (`[0x32..0x131]`); the report is live minus baseline `0x252`.

## Open

- Whether 1.36 honours the `d/testhk` hostname override at all — the string is present, but presence
  is not a reference. Under investigation 2026-08-02.
- Where 1.36 sources its hostnames. For the disc build `HOSTS.md` establishes they come from disc
  string resources rather than the executable; that must be re-checked here rather than assumed.
- The cause of `0703:00000000` (dialog 1795, *"A network server error has occurred"*) on a 1.36
  client pointed at this server. The **zero** code means nothing answered, as distinct from a server
  answering with an error.
