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
    <figure
      className="relative m-0 flex items-center justify-center overflow-hidden rounded-[0.4rem] border border-[rgb(122_78_10_/_0.22)] bg-[#fffdf8]"
      data-slot={slot}
      style={{ aspectRatio: ratio }}
    >
      {src ? (
        // eslint-disable-next-line @next/next/no-img-element
        <img className="h-full w-full object-cover" src={src} alt={alt ?? label} />
      ) : (
        <figcaption className="flex flex-col items-center gap-[0.3rem] p-3 text-center">
          <span className="font-display text-[0.84rem] text-purple-900 sm:text-[0.98rem]">{label}</span>
          <span className="text-[0.64rem] tracking-[0.03em] text-gold-ink sm:text-[0.72rem]">{need}</span>
        </figcaption>
      )}
    </figure>
  );
}
