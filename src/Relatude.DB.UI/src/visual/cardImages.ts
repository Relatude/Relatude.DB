/**
 * The records of a card pictures response, handed to `onRecord` as they arrive: the admin UI's route,
 * an endpoint's facet search (explorer/facetSource.ts) and the CMS's chart write the same stream (CardPictures.cs).
 */
export async function readCardImages(response: Response, onRecord: (id: number, status: number, bytes: Uint8Array, region: Float32Array | null) => void): Promise<void> {
  // records: int32 id, uint8 status, uint8 flags, int32 length, [4 float32 of region when flags bit 0], bytes -
  // parsed as the chunks come in
  const headerSize = 10;
  let buffer = new Uint8Array(64 * 1024);
  let end = 0; // bytes held
  let start = 0; // the first byte not yet consumed
  const consume = () => {
    while (end - start >= headerSize) {
      const view = new DataView(buffer.buffer, buffer.byteOffset + start, headerSize);
      const length = view.getInt32(6, true);
      if (length < 0) throw new Error("A picture record is malformed.");
      const flags = view.getUint8(5);
      const regionSize = (flags & 1) !== 0 ? 16 : 0;
      if (end - start < headerSize + regionSize + length) return;
      const id = view.getInt32(0, true);
      const status = view.getUint8(4);
      let region: Float32Array | null = null;
      if (regionSize > 0) {
        const r = new DataView(buffer.buffer, buffer.byteOffset + start + headerSize, 16);
        region = new Float32Array([r.getFloat32(0, true), r.getFloat32(4, true), r.getFloat32(8, true), r.getFloat32(12, true)]);
      }
      const at = start + headerSize + regionSize;
      const bytes = buffer.slice(at, at + length);
      start = at + length;
      onRecord(id, status, bytes, region);
    }
  };
  const append = (chunk: Uint8Array) => {
    if (start > 0 && start === end) {
      start = 0;
      end = 0;
    }
    if (end + chunk.length > buffer.length) {
      // room for what is held plus the chunk, dropping what has been consumed
      const held = end - start;
      let size = buffer.length;
      while (size < held + chunk.length) size *= 2;
      const next = new Uint8Array(size);
      next.set(buffer.subarray(start, end), 0);
      buffer = next;
      end = held;
      start = 0;
    }
    buffer.set(chunk, end);
    end += chunk.length;
  };
  if (!response.body) {
    append(new Uint8Array(await response.arrayBuffer()));
    consume();
    return;
  }
  const reader = response.body.getReader();
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    if (value) {
      append(value);
      consume();
    }
  }
  consume();
}
