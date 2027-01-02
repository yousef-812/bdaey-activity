/**
 * A place for one of Bdaey's own pictures.
 *
 * Until the picture exists the slot shows what it needs, in the same geometry the picture will
 * occupy, so the page's rhythm is already right. To fill one, put the file in
 * `apps/marketing/public/images/` and pass `src`; see apps/marketing/README.md for the list.
 */
type PhotoSlotProps = {
  slot: string;
  label: string;
  need: string;
  ratio: string;
  src?: string;
  alt?: string;
};

export default function PhotoSlot({ slot, label, need, ratio, src, alt }: PhotoSlotProps) {
  return (
    <figure className="slot" data-slot={slot} style={{ aspectRatio: ratio }}>
      {src ? (
        // eslint-disable-next-line @next/next/no-img-element
        <img className="slot-image" src={src} alt={alt ?? label} />
      ) : (
        <>
          <figcaption className="slot-caption">
            <span className="slot-label">{label}</span>
            <span className="slot-need">{need}</span>
          </figcaption>
        </>
      )}
    </figure>
  );
}
