import { useCallback, useEffect, useState } from 'react';

import { API, headers } from '../api';

/**
 * The shop's face: its name, what the customer is told when paying, and what delivery costs to
 * each governorate.
 *
 * The payment instructions are the reason this screen exists: an order paid by wallet or
 * InstaPay only moves if the customer knows where to send the money, and that sentence lives on
 * the profile. Nothing here invents an endpoint - `GET /api/store/profile`,
 * `PATCH /api/store-settings/profile`, `GET /api/store/zones` and `PUT /api/store-settings/zones`
 * are the whole surface - and the two limits of it are shown rather than hidden: the zone list
 * is the active zones only, and a zone can be switched off but not deleted.
 */

export type Profile = {
  name: string;
  logoKey: string | null;
  whatsapp: string | null;
  paymentInstructions: string | null;
  returnPolicy: string | null;
  pickupEnabled: boolean;
};

export type Zone = { governorate: string; fee: number };

/** The profile fields this screen edits. */
export const PROFILE_FIELDS = ['name', 'whatsapp', 'paymentInstructions', 'returnPolicy', 'pickupEnabled'] as const;

export type ProfileField = (typeof PROFILE_FIELDS)[number];

export type FaceOptions = { active: boolean; onUnauthorized: () => void };

export function useStoreFace({ active, onUnauthorized }: FaceOptions) {
  const [profile, setProfile] = useState<Profile | null>(null);
  const [zones, setZones] = useState<Zone[]>([]);
  /** What the owner has typed, against what the API last said. */
  const [draft, setDraft] = useState<Partial<Profile>>({});
  const [fees, setFees] = useState<Record<string, string>>({});
  const [newZone, setNewZone] = useState({ governorate: '', fee: '' });
  const [notice, setNotice] = useState('');
  const [failed, setFailed] = useState(false);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    const [profileResponse, zonesResponse] = await Promise.all([
      fetch(`${API}/api/store/profile`, { credentials: 'include' }),
      fetch(`${API}/api/store/zones`, { credentials: 'include' }),
    ]);
    if (profileResponse.status === 401 || profileResponse.status === 403) {
      onUnauthorized();
      return;
    }
    if (!profileResponse.ok || !zonesResponse.ok) {
      setFailed(true);
      setNotice(`تعذر التحميل (${profileResponse.status})`);
      return;
    }
    const found = (await profileResponse.json()) as Profile;
    const list = (await zonesResponse.json()) as Zone[];
    setProfile({
      name: found.name,
      logoKey: found.logoKey,
      whatsapp: found.whatsapp,
      paymentInstructions: found.paymentInstructions,
      returnPolicy: found.returnPolicy,
      pickupEnabled: found.pickupEnabled,
    });
    setZones(list);
    setDraft({});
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

  /** Only what changed is sent: the API leaves a field it is not given alone. */
  const changedFields = PROFILE_FIELDS.filter((field) => draft[field] !== undefined);

  const saveProfile = useCallback(async () => {
    const body: Record<string, unknown> = {};
    for (const field of changedFields) {
      body[field] = draft[field];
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
      const problem = (await response.json().catch(() => ({}))) as { error?: string };
      setFailed(true);
      setNotice(`${response.status}: ${problem.error ?? 'تعذر الحفظ'}`);
      return;
    }
    const saved = (await response.json()) as Profile;
    setProfile(saved);
    setDraft({});
    setNotice('تم الحفظ');
  }, [changedFields, draft, onUnauthorized]);

  /** A zone is an upsert by governorate: the same call adds one and changes a fee. */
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
        const problem = (await response.json().catch(() => ({}))) as { error?: string };
        setFailed(true);
        setNotice(`${response.status}: ${problem.error ?? 'تعذر حفظ المحافظة'}`);
        return;
      }
      await load();
      setNotice(
        isActive
          ? `تم حفظ ${governorate}`
          : `${governorate} اتقفلت: مش هتظهر في القائمة تاني لأن القراءة بترجع المحافظات الشغالة بس.`,
      );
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
    zones,
    fees,
    setFee,
    newZone,
    setNewZone,
    notice,
    failed,
    busy,
    dirty: changedFields.length > 0,
    valueOf,
    edit,
    saveProfile,
    saveFee,
    switchOff,
    addZone,
    reload: load,
  };
}

export type StoreFace = ReturnType<typeof useStoreFace>;
