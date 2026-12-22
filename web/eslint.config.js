import angular from 'angular-eslint';
import { defineConfig, globalIgnores } from 'eslint/config';
import tseslint from 'typescript-eslint';

export default defineConfig([
  globalIgnores([
    '**/dist/',
    '**/.angular/',
    '**/playwright-report/',
    '**/test-results/',
    'packages/api-client/src/schema.ts',
  ]),
  {
    files: ['**/*.ts'],
    extends: [tseslint.configs.strict, tseslint.configs.stylistic],
  },
  {
    files: ['apps/clinic/**/*.ts'],
    extends: [angular.configs.tsRecommended],
    rules: {
      // An Angular component can be only a decorator and an empty class.
      '@typescript-eslint/no-extraneous-class': ['error', { allowWithDecorator: true }],
    },
    processor: angular.processInlineTemplates,
  },
  {
    files: ['apps/clinic/**/*.html'],
    extends: [angular.configs.templateRecommended, angular.configs.templateAccessibility],
  },
]);
