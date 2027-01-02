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

export type StageNumber = 1 | 2 | 3 | 4 | 5;

const ink = '#F7F3EC';
const gold = '#F2B544';
const panel = '#3A2560';

type Frame = {
  label: string;
  children: React.ReactNode;
};

function Frame({ label, children }: Frame) {
  return (
    <svg
      className="stage-art"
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
      <rect x="196" y="26" width="100" height="42" rx="9" />
      <rect x="196" y="79" width="100" height="42" rx="9" />
      <rect x="196" y="132" width="100" height="42" rx="9" />
      <path d="M206 47l5 5 9-10" stroke={gold} />
      <path d="M206 100l5 5 9-10" stroke={gold} />
      <path d="M206 153l5 5 9-10" stroke={gold} />
      <path d="M232 47h46M232 100h46M232 153h46" strokeOpacity="0.45" />

      <path d="M168 100H196" strokeDasharray="5 6" strokeOpacity="0.6" />

      <rect x="24" y="46" width="144" height="108" rx="11" fill={panel} fillOpacity="0.55" />
      <rect x="40" y="62" width="112" height="34" rx="7" stroke={gold} />
      <path d="M52 79h34" stroke={gold} strokeWidth="2.5" />
      <rect x="40" y="106" width="52" height="32" rx="7" />
      <path d="M50 122h32" strokeOpacity="0.5" />
      <rect x="100" y="106" width="52" height="32" rx="7" />
      <path d="M110 122h32" strokeOpacity="0.5" />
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
      <rect x="24" y="40" width="272" height="120" rx="11" fill={panel} fillOpacity="0.45" />
      <path d="M24 80h272M24 120h272" strokeOpacity="0.7" />

      <rect x="44" y="52" width="42" height="28" rx="4" />
      <rect x="94" y="52" width="28" height="28" rx="4" />
      <rect x="130" y="52" width="52" height="28" rx="4" />

      <rect x="44" y="92" width="30" height="28" rx="4" />
      <rect x="82" y="92" width="46" height="28" rx="4" stroke={gold} />
      <rect x="136" y="92" width="36" height="28" rx="4" />

      <rect x="44" y="132" width="52" height="28" rx="4" />
      <rect x="104" y="132" width="34" height="28" rx="4" />

      <rect x="196" y="96" width="84" height="52" rx="8" fill="#2B174A" />
      <path d="M210 132v-12M226 132v-20M242 132v-9" strokeWidth="4" strokeOpacity="0.75" />
      <path d="M258 132v-26" stroke={gold} strokeWidth="4" />
      <path d="M206 116h64" strokeOpacity="0.35" />
    </Frame>
  );
}

/** ٤ — the turn to small clothing shops: the shop floor itself, a rail and a counter. */
function ShopFloor() {
  return (
    <Frame label="رسم: محل الملابس التقليدي، بتعليقة الملابس والكاشير وأرضية المحل">
      <path d="M52 52h216" strokeOpacity="0.75" />
      <path d="M52 52v-10M268 52v-10" strokeOpacity="0.5" />

      <path d="M92 52v10M160 52v10M228 52v10" strokeOpacity="0.6" />
      <path d="M74 62h36v46a8 8 0 0 0 8 8h8" strokeOpacity="0.9" />
      <rect x="70" y="116" width="44" height="8" rx="4" strokeOpacity="0.5" />
      <path d="M142 62h36v46a8 8 0 0 0 8 8h8" strokeOpacity="0.9" />
      <rect x="138" y="116" width="44" height="8" rx="4" strokeOpacity="0.5" />
      <path d="M210 62h36v46a8 8 0 0 0 8 8h8" strokeOpacity="0.9" />
      <rect x="206" y="116" width="44" height="8" rx="4" strokeOpacity="0.5" />

      <path d="M40 152h240" strokeOpacity="0.75" />
      <rect x="40" y="152" width="240" height="26" rx="5" fill={panel} fillOpacity="0.6" />
      <rect x="196" y="158" width="34" height="14" rx="4" stroke={gold} />
      <path d="M64 165h56" strokeOpacity="0.4" />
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

const art: Record<StageNumber, () => React.JSX.Element> = {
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
