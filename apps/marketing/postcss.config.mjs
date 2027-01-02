/**
 * Tailwind v4 compiles through PostCSS. Next 16 picks this file up on its own, and the plugin
 * needs no tailwind.config.js: the design tokens live in app/globals.css under @theme.
 */
export default {
  plugins: {
    '@tailwindcss/postcss': {},
  },
};
