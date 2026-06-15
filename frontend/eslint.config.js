import js from '@eslint/js'
import globals from 'globals'
import reactHooks from 'eslint-plugin-react-hooks'
import reactRefresh from 'eslint-plugin-react-refresh'
import tseslint from 'typescript-eslint'
import { defineConfig, globalIgnores } from 'eslint/config'

export default defineConfig([
  globalIgnores(['dist']),
  {
    files: ['**/*.{ts,tsx}'],
    extends: [
      js.configs.recommended,
      tseslint.configs.recommended,
      reactHooks.configs.flat.recommended,
      reactRefresh.configs.vite,
    ],
    languageOptions: {
      globals: globals.browser,
    },
    rules: {
      // Data-fetching inside effects (useEffect(() => { load() }, [deps])) is a
      // well-established React pattern. react-hooks v7 added set-state-in-effect
      // which flags all such call sites; turning it off keeps the rule from
      // producing false positives across every data-fetching component.
      'react-hooks/set-state-in-effect': 'off',

      // react-hook-form's useForm / useFieldArray use internal React APIs in a
      // way that react-hooks v7 flags as "incompatible library". This is a false
      // positive — react-hook-form works correctly with React 18.
      'react-hooks/incompatible-library': 'off',
    },
  },
])
