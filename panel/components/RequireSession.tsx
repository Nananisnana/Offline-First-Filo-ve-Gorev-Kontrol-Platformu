"use client";

import { useRouter } from "next/navigation";
import { useEffect, useSyncExternalStore } from "react";
import { getSession } from "@/lib/session";

const subscribe = (cb: () => void) => {
  window.addEventListener("storage", cb);
  return () => window.removeEventListener("storage", cb);
};

/** Oturum yoksa /login'e yönlendirir. */
export default function RequireSession({ children }: { children: React.ReactNode }) {
  const router = useRouter();
  const hasSession = useSyncExternalStore(subscribe, () => getSession() !== null, () => false);
  const mounted = useSyncExternalStore(subscribe, () => true, () => false);

  useEffect(() => {
    if (mounted && !hasSession) router.replace("/login");
  }, [mounted, hasSession, router]);

  return hasSession ? <>{children}</> : null;
}
