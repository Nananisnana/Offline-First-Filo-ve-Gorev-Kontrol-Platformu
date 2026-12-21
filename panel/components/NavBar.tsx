"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useSyncExternalStore } from "react";
import { clearSession, getSession } from "@/lib/session";
import LiveIndicator from "./LiveIndicator";

const links = [
  { href: "/fleet", label: "Filo" },
  { href: "/missions", label: "Görevler" },
];

const subscribe = (cb: () => void) => {
  window.addEventListener("storage", cb);
  return () => window.removeEventListener("storage", cb);
};

export default function NavBar() {
  const pathname = usePathname();
  const router = useRouter();
  const email = useSyncExternalStore(
    subscribe,
    () => getSession()?.email ?? null,
    () => null,
  );

  if (pathname === "/login") return null;

  return (
    <nav className="border-b border-slate-200 bg-white">
      <div className="mx-auto flex max-w-6xl items-center gap-6 px-6 py-3">
        <span className="font-semibold">Filo Kontrol</span>
        {links.map((l) => (
          <Link
            key={l.href}
            href={l.href}
            className={pathname.startsWith(l.href) ? "font-medium text-sky-700" : "text-slate-600 hover:text-slate-900"}
          >
            {l.label}
          </Link>
        ))}
        <div className="ml-auto flex items-center gap-3 text-sm text-slate-600">
          <LiveIndicator />
          {email && <span>{email}</span>}
          <button
            className="rounded border border-slate-300 px-2 py-1 hover:bg-slate-100"
            onClick={() => {
              clearSession();
              router.push("/login");
            }}
          >
            Çıkış
          </button>
        </div>
      </div>
    </nav>
  );
}
