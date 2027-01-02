import type { PageNodeView } from '@bdaey/store-ui';

import { str, type Node } from './model';

/**
 * The tree the package renders, in the shape it expects: settings as JSON text.
 *
 * The page's own hero has no picture yet, and a hero without one falls back to words on a band of
 * colour - the variant the owner is not choosing between. The canvas shows the picture variant with
 * a real image from this shop's own media, and the settings panel says the picture is a preview
 * rather than letting the canvas imply the page already has one.
 */
const PREVIEW_HERO_IMAGES: Record<string, string> = {
  picture:
    '/images/t/11111111-1111-1111-1111-111111111111/6a5951a0-2da1-4672-a73d-ad1d877f978a/657665b7-5cfe-4f87-9f7b-b1aac263e0c8.jpg',
  banner:
    '/images/t/11111111-1111-1111-1111-111111111111/81b07868-fe7d-4f5c-824f-b70b7e3de1dc/4c97ad67-102a-4351-8bf8-5729d9e0aa4e.jpg',
};

function previewSettings(node: Node): Record<string, unknown> {
  if ((node.type === 'banner' || node.type === 'hero') && !str(node.settings, 'imageUrl')) {
    const variant = str(node.settings, 'variant', 'picture');
    // Words-only stays words-only; the two picture variants get different photographs so the
    // palette reads as three banners rather than the same one repeated.
    const image = PREVIEW_HERO_IMAGES[variant];
    if (image) {
      return { ...node.settings, imageUrl: image };
    }
  }
  return node.settings;
}

export function wireNodes(nodes: Node[]): PageNodeView[] {
  return nodes.map((node) => ({
    id: node.id,
    parentId: node.parentId,
    kind: node.kind,
    type: node.type,
    sort: node.sort,
    enabled: node.enabled,
    settings: JSON.stringify(previewSettings(node)),
  }));
}

