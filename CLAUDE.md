# PixelPipe

Asset pipeline for the Unity town "Echo3D". Reply to the user in Chinese. The living spec is `docs/HANDBOOK.md`: after every discussion add a section, a changelog row (附录 C) and bump the version on line 6.

## Frontend layout rules (`frontend/src`, handbook §55)

1. Spacing and page structure come only from `components/layout.tsx`: the five gap steps (xs/sm/md/lg/xl), `stack()`, `row()`, `<Page>`, `<PageTitle>`, `<Panel>`, `<Muted>`, `<ScrollColumn>`. A structure that appears a third time goes into layout.tsx instead of being copied.
2. Never hand-write `flex … gap-N` or a page shell's `max-w-*`; `npm run lint` runs `scripts/check-layout.mjs` and fails on it. shadcn parts under `components/ui/` are exempt.
3. Do not draw an outer ring or shadow on anything flush against a scrolling edge: a scroll container clips everything beyond its own edge. Draw borders inside (cards use `ring-inset`).
4. Scrollbars are always the global thin style; never default or hidden ones.

## Checks

`npx tsc -b` and `npm run lint` in `frontend/`; targeted `npx playwright test -g "..."` for what changed, not full sweeps while iterating.
5. A card's content is not wrapped in another bordered container (two borders): inside a Card use `stack`/`row`, not `Panel`; `Panel` is for page level only.
