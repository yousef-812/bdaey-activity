import type { Metadata } from 'next';
import Link from 'next/link';

import SiteFooter from '@/components/SiteFooter';
import SiteHeader from '@/components/SiteHeader';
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

export default function Story() {
  return (
    <>
      <SiteHeader />

      <main>
        <section className="story-hero">
          <div className="page">
            <p className="crumbs">
              <Link href="/">بدائي</Link> / الحكاية
            </p>
            <h1>{storyTitle}</h1>
            <p className="lede">{tagline}</p>
          </div>
        </section>

        <div className="page">
          {storySections.map((section) => (
            <section className="chapter" key={section.marker}>
              <span className="chapter-marker">{section.marker}</span>
              <h2>{section.title}</h2>

              {section.paragraphs.map((paragraph) => (
                <p key={paragraph.slice(0, 24)}>{paragraph}</p>
              ))}

              {section.lesson ? <p className="lesson-line">{section.lesson}</p> : null}

              {section.marker === '٠٦' ? (
                <>
                  <div className="lessons">
                    {lessons.map((row) => (
                      <div className="lesson-row" key={row.subject}>
                        <span className="subject">{row.subject}</span>
                        <p className="lesson">{row.lesson}</p>
                      </div>
                    ))}
                  </div>
                  <p className="lessons-note">{lessonsNote}</p>
                </>
              ) : null}
            </section>
          ))}
        </div>

        <section className="tagline">
          <div className="page">
            <p className="latin">Bdaey — Build. Run. Grow.</p>
            <p>{tagline}</p>
          </div>
        </section>
      </main>

      <SiteFooter />
    </>
  );
}
