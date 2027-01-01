import { useCallback, useEffect, useState } from 'react';

import { API, headers } from '../api';

/**
 * The shop's face: its name and logo, the colours it renders in, the blocks a customer reads on
 * the home page, what the customer is told when paying, and what delivery costs to each
 * governorate.
 *
 * Every call here is one the API already has. Two of them are new on purpose: the zone list is the
 * staff read, which carries the governorates the owner switched off (the guest read returns active
 * ones only, so a switched-off zone used to vanish with no way back), and a zone can now be
 * deleted outright. Nothing on this screen invents an endpoint.
 *
 * The palette is not corrected here. The API refuses a pair that would not read and says which two
 * colours clash, so this screen shows that sentence instead of quietly changing the owner's pick.
 */

export type Profile = {
  name: string;
  logoKey: string | null;
  whatsapp: string | null;
  paymentInstructions: string | null;
  returnPolicy: string | null;
  pickupEnabled: boolean;
};

/** The five colours the owner picks. The button text is computed from the primary, not picked. */
export type Palette = {
  primary: string;
  background: string;
  surface: string;
  text: string;
  muted: string;
};

export type FaceBlock = {
  announcement: { text: string | null; enabled: boolean };
  hero: { imageKey: string | null; line: string | null; buttonLabel: string | null; buttonHref: string | null };
  editorial: { imageKey: string | null; heading: string | null; body: string | null };
  trust: { lines: string[] };
  social: { instagram: string | null };
  delivery: { estimate: string | null };
};

/** One zone as the shop's staff sees it: switched-off ones included, with the id a delete needs. */
export type Zone = { id: string; governorate: string; fee: number; isActive: boolean };

/** What an upload answers: the key to save, and the URL to show. */
export type Uploaded = { imageKey: string; imageUrl: string };

/** The profile fields this screen edits. Colours and the logo are saved with them. */
export const PROFILE_FIELDS = ['name', 'whatsapp', 'paymentInstructions', 'returnPolicy', 'pickupEnabled'] as const;

export type ProfileField = (typeof PROFILE_FIELDS)[number];

export const PALETTE_TOKENS: { token: keyof Palette; label: string }[] = [
  { token: 'primary', label: 'اللون الأساسي' },
  { token: 'background', label: 'لون الخلفية' },
  { token: 'surface', label: 'لون الكروت' },
  { token: 'text', label: 'لون النص' },
  { token: 'muted', label: 'النص الثانوي' },
];

export const EMPTY_FACE: FaceBlock = {
  announcement: { text: null, enabled: false },
  hero: { imageKey: null, line: null, buttonLabel: null, buttonHref: null },
  editorial: { imageKey: null, heading: null, body: null },
  trust: { lines: [] },
  social: { instagram: null },
  delivery: { estimate: null },
};

type FaceOptions = { active: boolean; onUnauthorized: () => void };

async function problem(response: Response, fallback: string): Promise<string> {
  const body = (await response.json().catch(() => ({}))) as { error?: string };
  return `${response.status}: ${body.error ?? fallback}`;
}

export function useStoreFace({ active, onUnauthorized }: FaceOptions) {
  const [profile, setProfile] = useState<Profile | null>(null);
  const [palette, setPalette] = useState<Palette | null>(null);
  const [face, setFace] = useState<FaceBlock>(EMPTY_FACE);
  const [zones, setZones] = useState<Zone[]>([]);
  /** What the owner has typed, against what the API last said. */
  const [draft, setDraft] = useState<Partial<Profile>>({});
  const [colours, setColours] = useState<Partial<Palette>>({});
  const [blocks, setBlocks] = useState<FaceBlock | null>(null);
  const [fees, setFees] = useState<Record<string, string>>({});
  const [newZone, setNewZone] = useState({ governorate: '', fee: '' });
  const [notice, setNotice] = useState('');
  const [failed, setFailed] = useState(false);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    const [profileResponse, zonesResponse, faceResponse] = await Promise.all([
      fetch(`${API}/api/store/profile`, { credentials: 'include' }),
      // The staff read, not the guest one: it carries the zones that are switched off.
      fetch(`${API}/api/store-settings/zones`, { credentials: 'include' }),
      fetch(`${API}/api/store-settings/face`, { credentials: 'include' }),
    ]);
    if (profileResponse.status === 401 || profileResponse.status === 403) {
      onUnauthorized();
      return;
    }
    if (!profileResponse.ok || !zonesResponse.ok || !faceResponse.ok) {
      setFailed(true);
      setNotice(`تعذر التحميل (${profileResponse.status})`);
      return;
    }
    const found = (await profileResponse.json()) as Profile & { palette?: Palette };
    const list = (await zonesResponse.json()) as Zone[];
    const stored = (await faceResponse.json()) as FaceBlock;
    setProfile({
      name: found.name,
      logoKey: found.logoKey,
      whatsapp: found.whatsapp,
      paymentInstructions: found.paymentInstructions,
      returnPolicy: found.returnPolicy,
      pickupEnabled: found.pickupEnabled,
    });
    setPalette(
      found.palette === undefined
        ? null
        : {
            primary: found.palette.primary,
            background: found.palette.background,
            surface: found.palette.surface,
            text: found.palette.text,
            muted: found.palette.muted,
          },
    );
    setFace({ ...EMPTY_FACE, ...stored });
    setZones(list);
    setDraft({});
    setColours({});
    setBlocks(null);
    setFees(Object.fromEntries(list.map((zone) => [zone.governorate, String(zone.fee)])));
    setFailed(false);
  }, [onUnauthorized]);

  useEffect(() => {
    if (active) {
      void load();
    }
  }, [active, load]);

  const edit = useCallback(<K extends ProfileField>(field: K, value: Profile[K]) => {
    setDraft((current) => ({ ...current, [field]: value }));
  }, []);

  const valueOf = useCallback(
    <K extends ProfileField>(field: K): Profile[K] => {
      const typed = draft[field];
      if (typed !== undefined) {
        return typed as Profile[K];
      }
      return (profile?.[field] ?? (field === 'pickupEnabled' ? false : '')) as Profile[K];
    },
    [draft, profile],
  );

  const colourOf = useCallback(
    (token: keyof Palette): string => colours[token] ?? palette?.[token] ?? '#000000',
    [colours, palette],
  );

  const editColour = useCallback((token: keyof Palette, value: string) => {
    setColours((current) => ({ ...current, [token]: value }));
  }, []);

  const blockOf = useCallback((): FaceBlock => blocks ?? face, [blocks, face]);

  const editBlock = useCallback(
    (change: (current: FaceBlock) => FaceBlock) => {
      setBlocks((current) => change(current ?? face));
    },
    [face],
  );

  /** Only what changed is sent: the API leaves a field it is not given alone. */
  const changedFields = PROFILE_FIELDS.filter((field) => draft[field] !== undefined);
  const coloursChanged = Object.keys(colours).length > 0;

  const saveProfile = useCallback(async () => {
    const body: Record<string, unknown> = {};
    for (const field of changedFields) {
      body[field] = draft[field];
    }
    if (draft.logoKey !== undefined) {
      body.logoKey = draft.logoKey;
    }
    if (coloursChanged) {
      // The whole palette, not only the token that moved: the stored document is the owner's
      // picks, and a partial one would leave the rest to the defaults.
      body.colors = {
        primary: colourOf('primary'),
        background: colourOf('background'),
        surface: colourOf('surface'),
        text: colourOf('text'),
        muted: colourOf('muted'),
      };
    }
    if (Object.keys(body).length === 0) {
      setNotice('لا يوجد تغيير.');
      setFailed(false);
      return;
    }
    setBusy(true);
    setNotice('');
    setFailed(false);
    const response = await fetch(`${API}/api/store-settings/profile`, {
      method: 'PATCH',
      credentials: 'include',
      headers: headers(true),
      body: JSON.stringify(body),
    });
    setBusy(false);
    if (response.status === 401 || response.status === 403) {
      onUnauthorized();
      return;
    }
    if (!response.ok) {
      setFailed(true);
      setNotice(await problem(response, 'تعذر الحفظ'));
      return;
    }
    await load();
    setNotice('تم الحفظ');
  }, [changedFields, coloursChanged, colourOf, draft, load, onUnauthorized]);

  /** The six blocks go together: each one is sent as it stands, so saving cannot drop a block. */
  const saveFace = useCallback(async () => {
    setBusy(true);
    setNotice('');
    setFailed(false);
    const body = blockOf();
    const response = await fetch(`${API}/api/store-settings/face`, {
      method: 'PUT',
      credentials: 'include',
      headers: headers(true),
      body: JSON.stringify({
        announcement: { text: body.announcement.text, enabled: body.announcement.enabled },
        hero: body.hero,
        editorial: body.editorial,
        trust: { lines: body.trust.lines },
        social: { instagram: body.social.instagram },
        delivery: { estimate: body.delivery.estimate },
      }),
    });
    setBusy(false);
    if (response.status === 401 || response.status === 403) {
      onUnauthorized();
      return;
    }
    if (!response.ok) {
      setFailed(true);
      setNotice(await problem(response, 'تعذر حفظ الوجه'));
      return;
    }
    await load();
    setNotice('تم حفظ الوجه');
  }, [blockOf, load, onUnauthorized]);

  /**
   * A picture goes up before anything points at it: the upload answers a key, and the key is what
   * the logo or a block saves. Nothing here builds a URL from a name.
   */
  const upload = useCallback(
    async (file: File, target: 'logo' | 'hero' | 'editorial'): Promise<Uploaded | null> => {
      setBusy(true);
      setNotice('');
      setFailed(false);
      const form = new FormData();
      form.append('file', file);
      const response = await fetch(`${API}/api/store-settings/face/images`, {
        method: 'POST',
        credentials: 'include',
        headers: headers(false),
        body: form,
      });
      setBusy(false);
      if (response.status === 401 || response.status === 403) {
        onUnauthorized();
        return null;
      }
      if (!response.ok) {
        setFailed(true);
        setNotice(await problem(response, 'تعذر رفع الصورة'));
        return null;
      }
      const uploaded = (await response.json()) as Uploaded;
      if (target === 'logo') {
        setDraft((current) => ({ ...current, logoKey: uploaded.imageKey }));
      } else {
        editBlock((current) => ({ ...current, [target]: { ...current[target], imageKey: uploaded.imageKey } }));
      }
      setNotice('اترفعت الصورة. احفظ علشان تتثبت.');
      return uploaded;
    },
    [editBlock, onUnauthorized],
  );

  /** A zone is an upsert by governorate: the same call adds one, changes a fee and brings one back. */
  const putZone = useCallback(
    async (governorate: string, fee: number, isActive: boolean) => {
      setBusy(true);
      setNotice('');
      setFailed(false);
      const response = await fetch(`${API}/api/store-settings/zones`, {
        method: 'PUT',
        credentials: 'include',
        headers: headers(true),
        body: JSON.stringify({ governorate, fee, isActive }),
      });
      setBusy(false);
      if (response.status === 401 || response.status === 403) {
        onUnauthorized();
        return;
      }
      if (!response.ok) {
        setFailed(true);
        setNotice(await problem(response, 'تعذر حفظ المحافظة'));
        return;
      }
      await load();
      setNotice(isActive ? `تم حفظ ${governorate}` : `${governorate} اتقفلت: لسه في القائمة تحت، وتقدر ترجّعها.`);
    },
    [load, onUnauthorized],
  );

  const saveFee = useCallback(
    async (governorate: string) => {
      const typed = fees[governorate];
      const fee = Number(typed);
      if (typed === undefined || typed.trim() === '' || !Number.isFinite(fee) || fee < 0) {
        setFailed(true);
        setNotice('السعر لازم يكون رقم صفر أو أكتر.');
        return;
      }
      await putZone(governorate, fee, true);
    },
    [fees, putZone],
  );

  const switchOff = useCallback(
    async (governorate: string) => {
      const zone = zones.find((candidate) => candidate.governorate === governorate);
      if (!zone) {
        return;
      }
      await putZone(governorate, zone.fee, false);
    },
    [putZone, zones],
  );

  const restore = useCallback(
    async (governorate: string) => {
      const zone = zones.find((candidate) => candidate.governorate === governorate);
      if (!zone) {
        return;
      }
      await putZone(governorate, zone.fee, true);
    },
    [putZone, zones],
  );

  /** Deleting is for a governorate the shop no longer delivers to at all; switching off is enough otherwise. */
  const deleteZone = useCallback(
    async (zone: Zone) => {
      if (!window.confirm(`تحذف ${zone.governorate} خالص؟ الإيقاف بيخفيها من العميل وبيسيبها هنا؛ الحذف بيمسحها.`)) {
        return;
      }
      setBusy(true);
      setNotice('');
      setFailed(false);
      const response = await fetch(`${API}/api/store-settings/zones/${zone.id}`, {
        method: 'DELETE',
        credentials: 'include',
        headers: headers(false),
      });
      setBusy(false);
      if (response.status === 401 || response.status === 403) {
        onUnauthorized();
        return;
      }
      if (!response.ok) {
        setFailed(true);
        setNotice(await problem(response, 'تعذر الحذف'));
        return;
      }
      await load();
      setNotice(`اتمسحت ${zone.governorate}.`);
    },
    [load, onUnauthorized],
  );

  const addZone = useCallback(async () => {
    const governorate = newZone.governorate.trim();
    const fee = Number(newZone.fee);
    if (governorate.length === 0 || !Number.isFinite(fee) || fee < 0) {
      setFailed(true);
      setNotice('اكتب اسم المحافظة وسعر الشحن.');
      return;
    }
    await putZone(governorate, fee, true);
    setNewZone({ governorate: '', fee: '' });
  }, [newZone, putZone]);

  const setFee = useCallback((governorate: string, value: string) => {
    setFees((current) => ({ ...current, [governorate]: value }));
  }, []);

  return {
    title: 'المتجر',
    frameClass: 'builder',
    profile,
    palette,
    face,
    blockOf,
    editBlock,
    zones,
    fees,
    setFee,
    newZone,
    setNewZone,
    notice,
    failed,
    busy,
    dirty: changedFields.length > 0 || coloursChanged || draft.logoKey !== undefined,
    valueOf,
    edit,
    colourOf,
    editColour,
    upload,
    saveProfile,
    saveFace,
    saveFee,
    switchOff,
    restore,
    deleteZone,
    addZone,
    reload: load,
  };
}

export type StoreFace = ReturnType<typeof useStoreFace>;
