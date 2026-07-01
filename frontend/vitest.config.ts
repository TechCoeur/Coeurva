import { configDefaults, defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'

export default defineConfig({
  plugins: [react()],
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    globals: true,
    // e2e/*.spec.ts are Playwright specs run via `npm run test:e2e`, not vitest —
    // without this they get swept into `vitest run` by the default *.spec.ts glob
    // and fail immediately (test.describe() isn't valid outside the Playwright runner).
    exclude: [...configDefaults.exclude, 'e2e/**'],
  },
})
