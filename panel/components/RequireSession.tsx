"use client";

import { useRouter } from "next/navigation";
import { useEffect, useSyncExternalStore } from "react";
import { type Role, useSession } from "@/lib/session";

const noop = () => () => {};

/** Oturum yoksa (ya da jetonun süresi dolduysa) /login'e yönlendirir. `roles` verilirse diğer rollere uyarı gösterir. */
export default function RequireSession({ children, roles }: { children: React.ReactNode; roles?: Role[] }) {
  const router = useRouter();
  const session = useSession();
  const mounted = useSyncExternalStore(
    noop,
    () => true,
    () => false,
  );

  useEffect(() => {
    if (mounted && !session) router.replace("/login");
  }, [mounted, session, router]);

  if (!session) return null;
  if (roles && !roles.includes(session.role)) {
    return <p className="rounded bg-amber-500/10 p-3 text-amber-200">Bu sayfa için yetkiniz yok ({session.role}).</p>;
  }
  return <>{children}</>;
}
