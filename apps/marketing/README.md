# apps/marketing — Bdaey's two front doors

One Next app, one deployment, two hosts. `middleware.ts` is the whole of the routing between them.

| Host | Route | What it is |
| --- | --- | --- |
| `bdaey.com`, `www.bdaey.com` | `/` | The brand page: the idea, Bdaey Store as the first product, the story, the stages, the activities split commercial/private, the lessons, the gallery, and the way to reach it. |
| `store.bdaey.com` | `/store` (rewritten from `/`) | The store system: every part of it, what each does, and the prices. |
| any host | `/story` | The whole story, in Bdaey's own words. The homepage quotes two sentences and links here. |
| any host | `/store` | The same store page, so a preview URL can show it. |
| any host | `/pricing` | Redirects to `/store`. The old apex URL keeps working. |
| any host | `/join` | The signup form. Shared, whichever door the visitor came through. |

`demo.store.bdaey.com` and `client.store.bdaey.com` are not this app. The demo is `apps/web`, the
storefront, and the store page links to it.

## The story is his text

`app/story/content.ts` holds Bdaey's account of its own history, reproduced as written. The homepage
quotes from it; the `/story` page carries all of it. If a sentence there ever disagrees with the
homepage, that file is right and the homepage is wrong.

There are no dates anywhere, because he asked for the stages to be published as a sequence without
them. Do not add any.

## What still needs him

Only two things:

- **The pictures.** `components/PhotoSlot.tsx` draws a marked placeholder until a picture exists.
  Put the file in `public/images/` and pass `src` (and `alt`) to that slot in `app/page.tsx`.

  | Slot id | Where | What it needs |
  | --- | --- | --- |
  | `logo` | gallery, square | Bdaey's logo as SVG (preferred) or transparent PNG, 1:1, at least 800×800 |
  | `work-1` | gallery, wide | A horizontal photograph of the work, 4:3, at least 1600×1200 |
  | `work-2` | gallery, tall | A vertical photograph of the work, 3:4, at least 1200×1600 |
  | `store-screen` | gallery, wide | A screen capture of Bdaey Store, 16:10, at least 1600×1000 |
  | `place` | gallery, wide | Where the work happens, 4:3, at least 1600×1200 |
  | `detail` | gallery, square | One detail worth a second look, 1:1, at least 1200×1200 |

- **The contact details.** The contact block has a bracketed email and phone. The store enquiry
  route (`/join`) is real and already works.

No stock photography is used anywhere, and none of the placeholders pretend to be a photograph.

## Type and colour

Alexandria for headings, IBM Plex Sans Arabic for body, Inter for the Latin, all loaded through
`next/font/google` in `app/layout.tsx`. The palette is in `app/globals.css` and carries the contrast
ratios next to the tokens: deep purple `#2B174A`, warm gold `#F2B544`, warm ivory `#F7F3EC`, charcoal
`#24212B`. Gold is never used as text on ivory - that pair is 1.7:1 - so small gold on light grounds
is `--gold-ink` (`#7A4E0A`, 6.4:1) and pure gold is a background or sits on purple.
