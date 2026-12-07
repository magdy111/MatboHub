# The encrypted archive container (PAENC1)

Project Archiver writes ordinary `.pa.zip` archives by default. That format is the one the Mac app
and the Electron build read, and it does not change.

A user who asks for a password gets the same archive, encrypted whole, inside a container. This
document is the container, so the Mac app can read one when it is ready to. Until it does, an
encrypted archive is a Windows-only file, and the app says so when it writes one.

Everything here is little-endian, and every field is written in the order below.

## Layout

| Offset | Size | Field |
| --- | --- | --- |
| 0 | 8 | magic: the ASCII bytes `PAENC1\r\n` |
| 8 | 1 | version: `1` |
| 9 | 1 | key derivation: `1` means PBKDF2-HMAC-SHA256 |
| 10 | 4 | iteration count (uint32) |
| 14 | 16 | salt |
| 30 | 8 | nonce base |
| 38 | 8 | chunk size in bytes (uint64) |
| 46 | 8 | payload length in bytes (uint64): the length of the plain `.pa.zip` |
| 54 | ... | the chunks |
| end | 16 | the terminator chunk |

The header is 54 bytes. It is authenticated as associated data on every chunk, so a changed
iteration count, salt, nonce base, chunk size or payload length makes the file fail to open instead
of quietly deriving a different key.

## The key

```
key = PBKDF2-HMAC-SHA256(password = UTF-8 bytes of the password as typed, salt, iterations, 32 bytes)
```

The password is the exact string the user typed, encoded as UTF-8, with no Unicode normalisation.
A reader that normalises will fail on a password with combining characters; a writer that normalises
will produce a file another reader cannot open. Do not normalise.

This build writes 600000 iterations and refuses a file that asks for fewer than 100000 or more than
20000000.

## The chunks

The payload is cut into chunks of `chunk size` bytes, the last one shorter. Each chunk is encrypted
with AES-256-GCM:

```
nonce      = nonce base (8 bytes) || chunk index (uint32, big-endian)
additional = the 54 header bytes
ciphertext = AES-256-GCM(key, nonce, plaintext chunk, additional).ciphertext
tag        = AES-256-GCM(key, nonce, plaintext chunk, additional).tag      (16 bytes)
```

Each chunk is written as `ciphertext || tag`, so the file grows by 16 bytes per chunk.

After the last data chunk comes the terminator: one more chunk with the next index, no plaintext,
and its 16-byte tag written on its own. It exists so that a file with its tail cut off does not
open as a shorter archive. A reader must require it and must not accept the end of the file in its
place.

## Reading one

1. Read the header. Refuse anything that does not start with the magic, or whose version or key
   derivation is not `1`.
2. Derive the key.
3. Decrypt chunks until `payload length` bytes of plaintext have been produced. Any tag failure is
   "wrong password or damaged file"; GCM cannot tell those apart and a reader must not guess which.
4. Require the terminator chunk and verify its tag.
5. The plaintext is an ordinary `.pa.zip`. Nothing else about it changes.

## What this does not hide

The length of the archive, the number of chunks, and the fact that it is an encrypted Project
Archiver archive are all visible. The file names, the project and its media are not.
