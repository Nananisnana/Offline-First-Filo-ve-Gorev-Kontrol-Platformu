export default function StatusBadge({ online }: { online: boolean }) {
  return (
    <span
      className={`inline-flex items-center gap-1.5 rounded-full px-2 py-0.5 text-[11px] font-medium ring-1 ring-inset ${
        online
          ? "bg-emerald-500/10 text-emerald-300 ring-emerald-500/25"
          : "bg-rose-500/10 text-rose-300 ring-rose-500/25"
      }`}
    >
      <span className={`h-1.5 w-1.5 rounded-full ${online ? "bg-emerald-400" : "bg-rose-400"}`} />
      {online ? "çevrimiçi" : "çevrimdışı"}
    </span>
  );
}
