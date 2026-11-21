# Frontend states

- Standalone empty, blocked, and error messages use `EmptyState`, `ContentState`, or `ErrorState` from `src/components/states.tsx`. Place them directly on the canvas. Use a short title, a meaningful icon, and a next action when there is one.
- Use `InlineState` for short status messages next to visible content or controls. Avoid a card or an extra section heading just to display a standalone message.
- Run `npm run gate:ui` after editing state layouts. The same gate runs in `npm run lint` and `npm run build` and exits nonzero on violations.
