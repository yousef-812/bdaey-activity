# apps/marketing — Bdaey's two front doors

One Next app, one deployment, two hosts. `middleware.ts` is the whole of the routing between them.

| Host | Route | What it is |
| --- | --- | --- |
| `bdaey.com`, `www.bdaey.com` | `/` | The brand page: who Bdaey is, the story, the journey, the activities split into commercial and private, the gallery, and the way to reach it. |
| `store.bdaey.com` | `/store` (rewritten from `/`) | The store system: every part of it, what each one does, and the prices. |
| any host | `/store` | The same store page, so a preview URL can show it. |
| any host | `/pricing` | Redirects to `/store`. The old apex URL keeps working. |
| any host | `/join` | The signup form. Shared, whichever door the visitor came through. |

`demo.store.bdaey.com` and `client.store.bdaey.com` are not this app. The demo is `apps/web`, the
storefront, and the store page links to it.

## What still needs Bdaey's own words

Nothing on the brand page about Bdaey's history or its activities was supplied by Bdaey. Everything
invented would be a lie on a company's front door, so the page carries the gaps openly instead.

Search for `draft`, `[`, and `todo` in `app/page.tsx`:

- **The story** (`#story`): the paragraph about the education work and the move from it to building
  systems. Three bracketed places.
- **The journey** (`#journey`): four stops. `بدائي ستور` is the only one that is real. The education
  stop, the private-activity stop and the "what comes next" stop are placeholders with `[التاريخ]`.
- **The activities** (`#activities`): the commercial group has Bdaey Store (real) and one empty
  commercial card. The private group has two empty cards. Each needs a name and one line of what it
  is. Add or remove cards freely - the grid takes any number.
- **Contact** (`#contact`): an email address and a phone number. The store enquiry route (`/join`)
  is real and already works.
- **The pull quote** in `#story`: a first attempt at Bdaey's own sentence about the two kinds of
  work. Keep it, rewrite it, or drop it.

## The pictures

`components/PhotoSlot.tsx` draws a marked placeholder until a picture exists. To fill one, put the
file in `public/images/` and pass `src` (and `alt`) to that slot in `app/page.tsx`.

| Slot id | Where | What it needs |
| --- | --- | --- |
| `logo` | gallery, square | Bdaey's logo as SVG (preferred) or transparent PNG, 1:1, at least 800×800 |
| `work-1` | gallery, wide | A horizontal photograph of the work, 4:3, at least 1600×1200 |
| `work-2` | gallery, tall | A vertical photograph of the work, 3:4, at least 1200×1600 |
| `store-screen` | gallery, wide | A screen capture of Bdaey Store, 16:10, at least 1600×1000 |
| `place` | gallery, wide | Where the work happens, 4:3, at least 1600×1200 |
| `detail` | gallery, square | One detail worth a second look, 1:1, at least 1200×1200 |

No stock photography is used anywhere, and none of the placeholders pretend to be a photograph.

## Type and colour

Amiri for headings, Cairo for body, loaded through `next/font/google` in `app/layout.tsx`. The
palette is Bdaey's: deep green (`--green-900`), gold (`--gold-400`), cream (`--cream`), all in
`app/globals.css`.
