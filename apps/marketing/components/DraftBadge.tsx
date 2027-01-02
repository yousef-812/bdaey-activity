/**
 * The marker that keeps this page honest.
 *
 * Nothing on the page about Bdaey's history or its activities was supplied by Bdaey, so every part
 * that needs its own words carries this badge. It is deliberately visible: a draft that looks
 * finished is a draft that ships.
 */
export default function DraftBadge({ label = 'مسودة' }: { label?: string }) {
  return (
    <span className="draft-badge" data-draft="true">
      <span className="draft-dot" aria-hidden="true" />
      {label}
    </span>
  );
}
