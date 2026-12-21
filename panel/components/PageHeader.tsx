import Link from "next/link";

type Props = {
  title: React.ReactNode;
  description?: React.ReactNode;
  back?: { href: string; label: string };
  actions?: React.ReactNode;
};

/** Sayfa başlığı: geri bağlantısı, başlık, kısa açıklama ve sağda isteğe bağlı eylemler. */
export default function PageHeader({ title, description, back, actions }: Props) {
  return (
    <header className="mb-6 flex flex-wrap items-end justify-between gap-4 border-b border-slate-800/80 pb-5">
      <div className="min-w-0">
        {back && (
          <Link
            href={back.href}
            className="mb-2 inline-flex items-center gap-1 text-xs font-medium text-slate-400 transition-colors hover:text-sky-400"
          >
            <span aria-hidden>←</span> {back.label}
          </Link>
        )}
        <h1 className="truncate text-2xl font-semibold tracking-tight text-white">{title}</h1>
        {description && <p className="mt-1 text-sm text-slate-400">{description}</p>}
      </div>
      {actions}
    </header>
  );
}
