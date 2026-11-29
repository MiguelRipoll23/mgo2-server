meta:
  id: mgo2_cmd_4a50_s2c
  title: MGO2 0x4A50 pending notice (server to client)
  endian: be
  encoding: ISO-8859-1
doc: |
  ONE-AT-A-TIME PENDING NOTICE SLOT, server to client.

  TIER. Tier 1, read from MGO2.ELF. No capture in the corpus carries 0x4A50.

  BUILD. The addresses this schema was first written with (0xD387C8 dispatcher,
  0xD38804 compare tree, 0xD502C8 parser, 0xD5D018 reader) belong to a different
  build: in this image 0xD387C8 is `fres`/`fnmsubs`, 0xD502C8 is a float op and
  0xD5D018 is data, so none of them is the described code. The command **is**
  handled here, and everything below was read from it directly:
    * GAME dispatcher `dispatch_tcp_game_server_packet` at **0xF0494C**, a binary
      search over full ids; `cmpwi r3,0x4A50` at **0xF05048**, `beq` to the case
      body at **0xF05E08**.
    * The case body calls **0xF200DC** with the frame and nothing else.
    * Parser **0xF200DC** rejects a frame whose leading word is not 0x4A50
      (returns 0xFFFFFFBA), zeroes a 276-byte (0x114) stack record
      (`memset` at 0xF20140), reads the four fields below in order, then copies
      the record into the session at **session+0x28EFC** with length 0x114.

  NOT THE 0x4C STUB FAMILY. The eight `id & 0x1FF`-indexed stubs at 0xD39610,
  0xD39988, 0xD39C70, 0xD3A008, 0xD3A3B8, 0xD3A790, 0xD3AB38 and 0xD3AEF0 are a
  parameter/descriptor lookup — each scans its table in 0x20-byte steps for a key
  equal to `id & 0x1FF` — and are not the command table. Their bound `0x4B` and
  default at table+0x130 say nothing about 0x4A50; the dispatcher above does.

  WIRE. Thirteen bytes, then a **fixed-width** text block whose width the flags
  choose:

      code(4) | flags(1) | argument_a(4) | argument_b(4) | text(0, 64 or 256)

  So the packet is **13, 77 or 269 bytes**, never another size. The 276 bytes are
  the in-memory record and never appear on the wire. The record's +0x05..+0x07
  are stack padding, which is why `argument_a` starts at wire offset 5.

  CODES. After the parse, 0xF200DC compares `notice_code` against 0x4A87, 0x4AD0,
  0x4AD2, 0x4AD3, 0x4AD5, 0x4AD6, 0x4AD7, 0x4AD8 and 0x4B10 (0xF20240-0xF20294).
  No comparison against 0x4AD1 or 0x4AD4 exists in the parser, so those two take
  the default tail. The 0x4ADx arms reach 0xF20298, which ORs 0x02 into the
  record's flags byte at record+0x04 before the tail, so the stored notice is
  marked even though the wire flags did not carry the bit. Every value, matched
  or not, ends at `0xEFFA0C(session, 0x40, code)` — one UI event carrying the
  code. Two arms differ:
    * **0x4A87**: keeps a 128-entry u32 set at session+0x29158 from
      `argument_b`'s **high** sixteen bits (replace on hit, otherwise overwrite
      the smallest entry, which fills the zero slots first and evicts the minimum
      once full), and rewrites session+0x28F0A (argument_b) with its own low
      sixteen bits as a u32. Nothing in this image reads the set back: the parser
      is its only writer. The take path at 0xC5B5E8 special-cases 0x4A87 to
      dispatch UI event 0x3D0015 instead of copying the packet text. It is a
      client-side bag of numbers, not an audience, lobby or room selector.
      0x3D0015 is a literal (`lis r4,0x3d; ori r4,r4,0x15` at 0xC5B7CC): its
      only reference in the image is that call site, no listener is registered
      against it, and the target is field 8 of the `ssp` singleton, whose binding
      table exposes only that getter and state setters. The event can therefore
      reach only wildcard listeners, and no native consumer of the set exists in
      this image.
    * **0x4B10**: fires event **0x44** instead of 0x40 and zeroes the stored
      record.
  The nine 0x4AD0..0x4AD8 arms share the event-0x40 tail in this image; which
  ticker rendering each selects is [UNKNOWN] and needs the UI callback for event
  0x40. The earlier claim that nothing outside the nine does anything is wrong in
  one direction: any other code still fires event 0x40, so this server's
  0x4A68/0x4A71 reach the client; they are simply not the discriminated set.

  RENDERING. The UI takes the record with the take function **0xF003F8**
  (`if (*(u32*)(session+0x28EFC)) { memcpy(out, session+0x28EFC, 0x114); return
  code; }`), clears it with **0xEFFF28**, and renders it in **0xC59808**. That
  function switches on `code - 0x4A68` through the 153-entry jump table that
  begins at **0xC59920**, immediately after its `bctr`; every entry is a signed
  offset from that same address. The cases are **0x4A68 -> 0xC5A318**, **0x4A70
  -> 0xC59C30**, **0x4A71 -> 0xC59E60**, **0x4A87 -> 0xC59FB8**, and the default
  **0xC59B88** for everything outside the table, 0x4B10 included.
  The ticker case **0xC5A318** copies the record's text field:
  `strncpy(dest, record+0x10, 0x101)`. The maintenance cases do not. 0x4A71
  passes the record and the destination to a helper, and the clock is formatted
  by **0xC08E48(dest, hours, minutes)** -> `sprintf(dest, "%02d:%02d", ...)`,
  which refuses `minutes >= 60` and writes the clock over the destination. The
  default case loads a localized message with **0x9745D0** and copies it with
  **0xF9DCA0**. So the packet text is displayed **only by 0x4A68**; the
  maintenance and list notices ignore it.
seq:
  - id: notice_code
    type: u4
    doc: |
      [ELF] read first at 0xF200DC, the 0x4A50 check against it at 0xF20120.
      Compared against 0x4A87, 0x4AD0, 0x4AD2, 0x4AD3, 0x4AD5, 0x4AD6, 0x4AD7,
      0x4AD8 and 0x4B10. **Any** value fires UI event 0x40 with itself; 0x4A87
      updates the 128-entry table; 0x4B10 fires event 0x44 and clears the record.
      0 must not be sent: the slot's take function treats a zero leading word as
      "no notice pending".
  - id: notice_flags
    type: u1
    doc: |
      [ELF] read second, into record+0x04. Chooses the text block after
      `argument_b`: bit 0 set reads 256 bytes, bit 0 clear with bit 2 set reads
      64, neither reads none. The other six bits are [UNKNOWN].
      A server that clears both bits and still sends text leaves those bytes in
      the stream; a server that sets bit 0 must send all 256.
  - id: notice_arg_a
    type: u4
    doc: |
      [ELF] read third, into record+0x08. For the maintenance codes 0x4A70 and
      0x4A71 the client's renderer (**0xC59808**, case body **0xC5A050**) formats
      it as the **second** `%02d` of `%02d:%02d` — the **minutes** half of the
      maintenance clock. The format string is at **0x00FF1A70**. For every other
      code it is stored in the record and has no traced reader.
  - id: notice_arg_b
    type: u4
    doc: |
      [ELF] read fourth, into record+0x0C. For the maintenance codes 0x4A70 and
      0x4A71 the renderer above formats it as the **first** `%02d` of
      `%02d:%02d` — the **hours** half of the maintenance clock, rendered before
      the minutes. The 0x4A87 arm instead takes the **high sixteen bits** as the
      value maintained in the 128-entry table (`lhz r10,0x7C(r1)` at 0xF202AC,
      compared and inserted at 0xF202E8-0xF20310) and writes the **low sixteen
      bits** back over the argument in the record (0xF202CC); a zero high half
      clears the notice instead (0xF202D8). For every other code it is stored
      without a traced reader. The record's last four bytes, +0x110..+0x113, are
      never written from the wire.
  - id: text
    type: str
    encoding: ISO-8859-1
    pad-right: 0
    size: (notice_flags & 0x01) != 0 ? 256 : 64
    if: (notice_flags & 0x01) != 0 || (notice_flags & 0x04) != 0
    doc: |
      [ELF] 256-byte raw read into record+0x10 when bit 0 is set, 64-byte read
      when bit 2 is set and bit 0 is clear, no read otherwise. The reader
      consumes exactly N and writes a NUL at dest+N, so the NUL after a 256-byte
      read lands at record+0x110, inside the 0x114-byte record slot and not on
      the wire. Only **0x4A68** displays these bytes: its case at 0xC5A318 copies
      `record+0x10` with `strncpy(dest, ..., 0x101)`. The maintenance cases render
      the hours:minutes clock instead, and 0x4A87 raises a UI event without
      copying the text, so a text block on those codes is read and then unused.
