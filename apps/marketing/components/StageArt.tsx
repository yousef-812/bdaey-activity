/**
 * One drawing for each stage of the journey.
 *
 * The owner asked for a visual per stage, to carry the story rather than decorate it. These are
 * drawn, not sourced: flat shapes in his palette, no photographs, no faces, no invented screens.
 * Each one says the thing that made its stage different - a market of authorised teachers, a
 * project built for one client, a warehouse system, the shop floor, and one system over both
 * channels - with the same field, the same stroke weight and the same single gold accent, so the
 * five read as one family at any size.
 */

import type { ReactElement, ReactNode } from 'react';

export type StageNumber = 1 | 2 | 3 | 4 | 5;

const ink = '#F7F3EC';
const gold = '#F2B544';
const panel = '#3A2560';

type Frame = {
  label: string;
  children: ReactNode;
};

function Frame({ label, children }: Frame) {
  return (
    <svg
      className="block h-auto w-full rounded-[0.6rem]"
      viewBox="0 0 320 200"
      role="img"
      aria-label={label}
      preserveAspectRatio="xMidYMid meet"
      focusable="false"
    >
      <rect width="320" height="200" fill="#2B174A" />
      <g fill="none" stroke={ink} strokeOpacity="0.88" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
        {children}
      </g>
    </svg>
  );
}

/** ١ — a platform where authorised teachers and students meet, book a session, and hold a wallet. */
function Teachers() {
  return (
    <Frame label="رسم: منصة تجمع المعلمين المجازين بالطلاب، فيها حجز الجلسات والمحفظة">
      <rect x="200" y="24" width="96" height="44" rx="9" />
      <rect x="200" y="78" width="96" height="44" rx="9" />
      <rect x="200" y="132" width="96" height="44" rx="9" />
      <path d="M210 46l5 5 9-10" stroke={gold} />
      <path d="M210 100l5 5 9-10" stroke={gold} />
      <path d="M210 154l5 5 9-10" stroke={gold} />
      <path d="M234 40h48M234 52h30" strokeOpacity="0.4" />
      <path d="M234 94h48M234 106h30" strokeOpacity="0.4" />
      <path d="M234 148h48M234 160h30" strokeOpacity="0.4" />

      <path d="M172 100h24" strokeDasharray="5 6" strokeOpacity="0.55" />

      <rect x="24" y="52" width="144" height="96" rx="11" fill={panel} fillOpacity="0.55" />
      <rect x="40" y="66" width="112" height="10" rx="5" stroke={gold} />
      <path d="M40 90h96M40 104h64" strokeOpacity="0.45" />
      <circle cx="52" cy="128" r="7" stroke={gold} />
      <path d="M68 128h44" strokeOpacity="0.45" />
    </Frame>
  );
}

/** ٢ — one client at a time: a project built for a single customer, then the next. */
function ClientWork() {
  return (
    <Frame label="رسم: مشاريع الويب، كل مشروع مبني لعميل واحد ثم يليه غيره">
      <rect x="108" y="38" width="140" height="94" rx="9" strokeOpacity="0.3" />
      <rect x="88" y="58" width="140" height="94" rx="9" strokeOpacity="0.55" />
      <rect x="56" y="80" width="150" height="100" rx="10" fill={panel} fillOpacity="0.5" />
      <path d="M56 98h150" strokeOpacity="0.7" />
      <circle cx="68" cy="89" r="2.6" fill={ink} stroke="none" fillOpacity="0.6" />
      <circle cx="78" cy="89" r="2.6" fill={ink} stroke="none" fillOpacity="0.6" />
      <rect x="70" y="112" width="66" height="10" rx="5" stroke={gold} />
      <path d="M70 136h122M70 150h92" strokeOpacity="0.45" />
      <path d="M70 164h52" strokeOpacity="0.45" />

      <rect x="228" y="80" width="68" height="56" rx="9" />
      <circle cx="262" cy="100" r="7" stroke={gold} />
      <path d="M246 120h32" strokeOpacity="0.5" />
      <path d="M206 108h22" strokeDasharray="5 6" strokeOpacity="0.6" />
    </Frame>
  );
}

/** ٣ — the ERP: stock on shelves, what is moving, and the day's work in one place. */
function Warehouse() {
  return (
    <Frame label="رسم: نظام إدارة الشركات والمصانع، بأرصدة المخزون والمستودعات والعمل اليومي">
      <rect x="20" y="34" width="176" height="132" rx="10" fill={panel} fillOpacity="0.45" />
      <path d="M20 78h176M20 122h176" strokeOpacity="0.6" />

      <rect x="36" y="48" width="40" height="26" rx="4" />
      <rect x="84" y="48" width="26" height="26" rx="4" />
      <rect x="118" y="48" width="50" height="26" rx="4" />

      <rect x="36" y="92" width="30" height="26" rx="4" />
      <rect x="74" y="92" width="44" height="26" rx="4" stroke={gold} />
      <rect x="126" y="92" width="42" height="26" rx="4" />

      <rect x="36" y="134" width="52" height="24" rx="4" />
      <rect x="96" y="134" width="30" height="24" rx="4" />

      <rect x="212" y="44" width="84" height="112" rx="10" fill={panel} fillOpacity="0.45" />
      <rect x="226" y="60" width="14" height="14" rx="3" strokeOpacity="0.6" />
      <path d="M229 67l3 3 6-7" stroke={gold} />
      <path d="M250 67h30" strokeOpacity="0.4" />
      <rect x="226" y="88" width="14" height="14" rx="3" strokeOpacity="0.6" />
      <path d="M229 95l3 3 6-7" stroke={gold} />
      <path d="M250 95h30" strokeOpacity="0.4" />
      <rect x="226" y="116" width="14" height="14" rx="3" strokeOpacity="0.6" />
      <path d="M250 123h30" strokeOpacity="0.4" />
      <path d="M226 144h54" strokeOpacity="0.25" />
    </Frame>
  );
}

/** ٤ — the turn to small clothing shops: the shop floor itself, a rail of clothes and a counter. */
const shirt = (x: number) => `M${x - 15} 66h13l6-6h10l6 6h13v11h-8v35h-32V77h-8z`;

function ShopFloor() {
  return (
    <Frame label="رسم: محل الملابس التقليدي، بتعليقة الملابس والكاشير وأرضية المحل">
      <path d="M40 46h240" strokeOpacity="0.75" />
      <path d="M92 46v12M160 46v12M228 46v12" strokeOpacity="0.5" />

      <path d={shirt(92)} />
      <path d={shirt(160)} />
      <path d={shirt(228)} stroke={gold} />

      <path d="M34 152h252" strokeOpacity="0.75" />
      <rect x="34" y="152" width="252" height="28" rx="5" fill={panel} fillOpacity="0.6" />
      <rect x="198" y="159" width="36" height="14" rx="4" stroke={gold} />
      <path d="M56 166h60" strokeOpacity="0.35" />
    </Frame>
  );
}

/** ٥ — today: one system over the shop floor and the online store, with Bdaey running it. */
function OneSystem() {
  return (
    <Frame label="رسم: نظام واحد يدير المحل في الفرع وعبر الإنترنت، وتشغّله بدائي">
      <rect x="20" y="74" width="74" height="60" rx="8" />
      <path d="M20 88h74" strokeOpacity="0.6" />
      <path d="M38 134v-18h18v18" strokeOpacity="0.7" />
      <path d="M66 104h16v12H66z" strokeOpacity="0.7" />

      <rect x="226" y="64" width="74" height="80" rx="8" />
      <path d="M226 82h74" strokeOpacity="0.6" />
      <circle cx="236" cy="73" r="2.6" fill={ink} stroke="none" fillOpacity="0.6" />
      <path d="M240 98h46M240 112h34M240 126h42" strokeOpacity="0.45" />

      <path d="M94 104h32" strokeDasharray="5 6" strokeOpacity="0.55" />
      <path d="M194 104h32" strokeDasharray="5 6" strokeOpacity="0.55" />

      <rect x="126" y="76" width="68" height="56" rx="10" fill={panel} fillOpacity="0.6" stroke={gold} />
      <circle cx="160" cy="104" r="9" stroke={gold} />
      <circle cx="160" cy="104" r="3.4" fill={gold} stroke="none" />
    </Frame>
  );
}

const art: Record<StageNumber, () => ReactElement> = {
  1: Teachers,
  2: ClientWork,
  3: Warehouse,
  4: ShopFloor,
  5: OneSystem,
};

export default function StageArt({ stage }: { stage: StageNumber }) {
  const Art = art[stage];
  return <Art />;
}
