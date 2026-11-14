import { defineConfig } from 'vitest/config';
import path from 'path';

// The importer and amlengine-js are loaded from the FPB.js checkout, outside this root.
const fpbjs = path.resolve(process.env.FPBJS_DIR ?? '../../../../FPB.JS');

export default defineConfig({
  server: { fs: { allow: ['.', fpbjs] } },
  test: { include: ['*.test.js'] },
});
