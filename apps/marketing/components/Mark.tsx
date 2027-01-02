/**
 * Bdaey's mark: two squares, one turned a half turn, and the circle where they meet. It is drawn
 * rather than loaded, so it stays sharp at every size and costs no request. The wordmark beside it
 * is type, in Amiri.
 */
export default function Mark({ className }: { className?: string }) {
  return (
    <svg
      className={className}
      viewBox="0 0 48 48"
      role="img"
      aria-label="شعار بدائي"
      focusable="false"
    >
      <rect x="12" y="12" width="24" height="24" fill="none" stroke="currentColor" strokeWidth="1.5" />
      <rect
        x="12"
        y="12"
        width="24"
        height="24"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.5"
        transform="rotate(45 24 24)"
      />
      <circle cx="24" cy="24" r="4.6" fill="none" stroke="currentColor" strokeWidth="1.5" />
    </svg>
  );
}
