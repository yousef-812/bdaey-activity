import type { Metadata } from 'next';
import Link from 'next/link';

import SiteFooter from '@/components/SiteFooter';
import SiteHeader from '@/components/SiteHeader';
import StageArt, { type StageNumber } from '@/components/StageArt';
import { page } from '@/components/styles';
import { lessons, lessonsNote, storySections, storyTitle, tagline } from './content';

/**
 * The whole story, at /story.
 *
 * Every paragraph here is Bdaey's own text, reproduced as written. The homepage quotes two
 * sentences from it and links here rather than compressing the rest; a summary of somebody's
 * history is a different history.
 */

export const metadata: Metadata = {
  title: 'حكاية بدائي',
  description: 'حكاية بدائي بكلماتها: من أول منصة لتحفيظ القرآن، إلى تطوير المواقع، إلى أنظمة إدارة الشركات، إلى Bdaey Store.',
};

// Chapters 1 to 5 are the five stages of the journey, and each one carries its drawing.
const chapterArt: Record<string, StageNumber> = {
  '٠١': 1,
  '٠٢': 2,
  '٠٣': 3,
  '٠٤': 4,
  '٠٥': 5,
};

export default function Story() {
  return (
    <>
      <SiteHeader />

      <main>
        <section className="bg-purple-900 py-[clamp(2.75rem,6vw,4.5rem)] text-ivory">
          <div className={page}>
            <p className="mb-[1.2rem] text-[0.82rem] text-[rgb(247_243_236_/_0.7)]">
              <Link className="border-b border-[rgb(242_181_68_/_0.5)] text-gold-300 no-underline" href="/">بدائي</Link> / الحكاية
            </p>
            <h1 className="max-w-[34ch] text-[clamp(1.85rem,4vw,3rem)] text-[#fdfbf6]">{storyTitle}</h1>
            <p className="mt-[0.9rem] max-w-[46ch] text-[rgb(247_243_236_/_0.82)]">{tagline}</p>
          </div>
        </section>

        <div className={page}>
          {storySections.map((section) => (
            <section
              className="border-t border-line py-[clamp(2.25rem,4.5vw,3.5rem)] first:border-t-0"
              data-chapter={section.marker}
              key={section.marker}
            >
              <span className="font-latin mb-2 block text-[0.78rem] font-semibold tracking-[0.16em] text-gold-ink">
                {section.marker}
              </span>
              <h2 className="mb-4 max-w-[40ch] text-[clamp(1.4rem,2.6vw,1.95rem)]">{section.title}</h2>

              {chapterArt[section.marker] ? (
                <div className="mb-6 max-w-[30rem]">
                  <StageArt stage={chapterArt[section.marker]} />
                </div>
              ) : null}

              {section.paragraphs.map((paragraph) => (
                <p className="max-w-[68ch] text-[1.03rem] leading-[2.05] text-[#2f2a3a]" key={paragraph.slice(0, 24)}>
                  {paragraph}
                </p>
              ))}

              {section.lesson ? (
                <p className="my-[1.6rem] max-w-[46ch] font-display text-[clamp(1.05rem,2vw,1.3rem)] font-semibold text-purple-900">
                  {section.lesson}
                </p>
              ) : null}

              {section.marker === '٠٦' ? (
                <>
                  <div className="border-t border-line-strong">
                    {lessons.map((row) => (
                      <div
                        className="grid items-baseline gap-x-[1.5rem] gap-y-[0.15rem] border-b border-line py-[1.05rem] md:grid-cols-[minmax(0,0.9fr)_minmax(0,1.6fr)] md:gap-y-[0.4rem]"
                        key={row.subject}
                      >
                        <span className="font-display text-[1.05rem] font-semibold text-purple-900">{row.subject}</span>
                        <p className="m-0 text-muted">{row.lesson}</p>
                      </div>
                    ))}
                  </div>
                  <p className="mt-[1.5rem] max-w-[62ch] text-muted">{lessonsNote}</p>
                </>
              ) : null}
            </section>
          ))}
        </div>

        <section className="border-t border-line py-[clamp(2.5rem,5vw,3.5rem)] text-center">
          <div className={page}>
            <p className="font-latin m-0 mb-[0.6rem] text-[0.8rem] font-semibold tracking-[0.22em] text-gold-ink uppercase">
              Bdaey — Build. Run. Grow.
            </p>
            <p className="m-0 font-display text-[clamp(1.15rem,2.4vw,1.6rem)] text-purple-900">{tagline}</p>
          </div>
        </section>
      </main>

      <SiteFooter />
    </>
  );
}
