import { useEffect, useMemo, useRef, useState } from "react";
import { archiveSummary, getGameLogsArchive, GameLogsArchive, humanBytes } from "@/lib/gameLogsArchive";
import { getGlobalStatistics, GlobalStatistics } from "@/lib/stats";
import { Users, Database, Download, Gauge, LineChart, TreePine, Building, Trophy, Target, Activity } from "lucide-react";


function useCountUp(target: number, durationMs = 900) {
  const [value, setValue] = useState(0);
  const rafRef = useRef<number | null>(null);

  useEffect(() => {
    const start = performance.now();
    const animate = (now: number) => {
      const elapsed = now - start;
      const t = Math.min(1, elapsed / durationMs);
      const eased = 1 - Math.pow(1 - t, 3); // easeOutCubic
      setValue(Math.round(target * eased));
      if (t < 1) rafRef.current = requestAnimationFrame(animate);
    };
    rafRef.current = requestAnimationFrame(animate);
    return () => {
      if (rafRef.current) cancelAnimationFrame(rafRef.current);
    };
  }, [target, durationMs]);

  return value;
}

function BigStat({
  title,
  icon,
  value,
  hint,
}: {
  title: string;
  icon: React.ReactNode;
  value: string;
  hint?: string;
}) {
  return (
    <div className="relative overflow-hidden rounded-2xl border border-slate-200 dark:border-slate-700 bg-white/90 dark:bg-slate-800/80 backdrop-blur-sm p-5 shadow-sm">
      <div className="absolute -top-6 -right-6 w-24 h-24 rounded-full bg-amber-500/10 blur-2xl" />
      <div className="flex items-center gap-3">
        <div className="inline-flex items-center justify-center w-11 h-11 rounded-xl bg-amber-50 dark:bg-amber-900/30 text-amber-600 dark:text-amber-300 border border-amber-100/70 dark:border-amber-800">
          {icon}
        </div>
        <div className="text-xs uppercase tracking-wide text-slate-500 dark:text-slate-400">
          {title}
        </div>
      </div>
      <div className="mt-2 text-3xl font-bold tracking-tight text-slate-900 dark:text-slate-100">
        {value}
      </div>
      {hint && <div className="mt-1 text-xs text-slate-500 dark:text-slate-400">{hint}</div>}
    </div>
  );
}

export default function HomePage() {
  const [stats, setStats] = useState<GlobalStatistics | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const [archive, setArchive] = useState<GameLogsArchive | null>(null);
  const [archiveLoading, setArchiveLoading] = useState(false);

  const [downloading, setDownloading] = useState(false);

  const [toast, setToast] = useState<string | null>(null);

  // Fetch global statistics
  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        setLoading(true);
        setError(null);
        const data = await getGlobalStatistics();
        if (!cancelled) setStats(data);
      } catch (e) {
        console.error(e);
        if (!cancelled) setError("Failed to load statistics. Please try again later.");
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  // Fetch the latest archive's name, size and build date
  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        setArchiveLoading(true);
        const latest = await getGameLogsArchive();
        if (!cancelled) setArchive(latest);
      } catch (e) {
        console.warn("Could not fetch latest archive info", e);
      } finally {
        if (!cancelled) setArchiveLoading(false);
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  // Toast helper
  const showToast = (msg: string, ttl = 3500) => {
    setToast(msg);
    window.setTimeout(() => setToast(null), ttl);
  };

  const totalGames = stats?.totalIndexedGames ?? 0;
  const scrapedGames = stats?.scrapedGamesTotal ?? 0;

  const playersAnim = useCountUp(stats?.totalPlayers ?? 0);
  const totalGamesAnim = useCountUp(totalGames);
  const scrapedAnim = useCountUp(scrapedGames);
  const cardDrawsAnim = useCountUp(stats?.totalCardDraws ?? 0);
  const greeneriesAnim = useCountUp(stats?.totalNumberOfGreeneries ?? 0);
  const citiesAnim = useCountUp(stats?.totalNumberOfCities ?? 0);
  const awardsAnim = useCountUp(stats?.totalNumberOfAwards ?? 0);
  const milestonesAnim = useCountUp(stats?.totalNumberOfMilestones ?? 0);
  // The archive is over 13 GB: the browser downloads it straight from storage. The link is only
  // valid for a day, so ask for a fresh one on every click rather than reuse the one from page load.
  const handleDownload = async () => {
    try {
      setDownloading(true);
      const latest = await getGameLogsArchive();
      if (!latest) {
        showToast("The dataset archive is not available right now. Please try again later.", 5000);
        return;
      }
      setArchive(latest);
      window.location.assign(latest.downloadUrl);
      showToast(`Download started: ${latest.fileName} (${humanBytes(latest.sizeInBytes)}). Your browser shows the progress.`, 6000);
    } catch (e) {
      console.error("Download failed", e);
      showToast("Failed to start the download. Please try again.", 5000);
    } finally {
      setDownloading(false);
    }
  };

  return (
    <div className="space-y-10">
      {/* Toast */}
      {toast && (
        <div className="fixed top-4 right-4 z-[70]">
          <div className="rounded-lg bg-slate-900 text-white px-4 py-2 shadow-lg text-sm">
            {toast}
          </div>
        </div>
      )}

      {/* Hero with gradient, glow and pattern */}
      <section className="relative overflow-hidden rounded-3xl border border-slate-200 dark:border-slate-700 bg-gradient-to-r from-amber-50 via-orange-50 to-rose-50 dark:from-slate-800 dark:via-slate-800 dark:to-slate-900 p-8 shadow-sm">
        <div className="pointer-events-none absolute -top-24 -left-24 h-72 w-72 rounded-full bg-amber-400/20 blur-3xl" />
        <div className="pointer-events-none absolute -bottom-24 -right-24 h-72 w-72 rounded-full bg-rose-400/20 blur-3xl" />
        <div
          className="absolute inset-0 opacity-[0.04] dark:opacity-[0.08] pointer-events-none"
          style={{
            backgroundImage:
              "radial-gradient(circle at 1px 1px, currentColor 1px, transparent 0)",
            backgroundSize: "18px 18px",
            color: "#0f172a",
          }}
        />

        <div className="relative flex flex-col gap-6">
          <div>
            <h1 className="text-4xl md:text-5xl font-extrabold tracking-tight text-slate-900 dark:text-slate-100">
              Terraforming Mars Statistics
            </h1>
            <p className="mt-3 text-slate-600 dark:text-slate-400 text-lg">
              Full gamelogs collected from games played on Board Game Arena
            </p>
          </div>

          {/* Quick stats row (indexed / scraped) */}
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
            <div className="rounded-2xl border border-slate-200 dark:border-slate-700 bg-white/70 dark:bg-slate-900/50 backdrop-blur p-5">
              <div className="flex items-center gap-3 text-slate-700 dark:text-slate-200">
                <Database className="w-5 h-5 text-amber-600 dark:text-amber-300" />
                <div className="text-sm font-semibold">Indexed Games</div>
              </div>
              <div className="mt-2 text-3xl font-bold text-slate-900 dark:text-slate-100">
                {totalGamesAnim.toLocaleString()}
              </div>
            </div>
            <div className="rounded-2xl border border-slate-200 dark:border-slate-700 bg-white/70 dark:bg-slate-900/50 backdrop-blur p-5">
              <div className="flex items-center gap-3 text-slate-700 dark:text-slate-200">
                <Download className="w-5 h-5 text-amber-600 dark:text-amber-300" />
                <div className="text-sm font-semibold">Collected Gamelogs</div>
              </div>
              <div className="mt-2 text-3xl font-bold text-slate-900 dark:text-slate-100">
                {scrapedAnim.toLocaleString()}
              </div>
            </div>
          </div>

          {/* Download CTA */}
          <div className="flex flex-wrap items-center gap-4">
            <div className="flex items-center gap-3">
              <button
                onClick={handleDownload}
                disabled={downloading}
                className="inline-flex items-center gap-2 rounded-xl bg-amber-600 hover:bg-amber-700 disabled:opacity-70 text-white px-4 py-2.5 shadow-sm"
              >
                {downloading ? (
                  <svg className="w-4 h-4 animate-spin" viewBox="0 0 24 24">
                    <circle className="opacity-25" cx="12" cy="12" r="10" stroke="white" strokeWidth="4"></circle>
                    <path className="opacity-75" fill="white" d="M4 12a8 8 0 018-8v4l3.5-3.5L12 0v4a8 8 0 100 16v4l3.5-3.5L12 20v4a8 8 0 01-8-8z"></path>
                  </svg>
                ) : (
                  <Download className="w-4 h-4" />
                )}
                {downloading ? "Starting download…" : "Download Full Dataset (.zip)"}
              </button>
              <div className="text-xs text-slate-600 dark:text-slate-400">
                {archiveLoading
                  ? "Fetching latest archive info…"
                  : archive
                  ? archiveSummary(archive)
                  : "Latest archive info unavailable"}
              </div>
            </div>

          </div>
        </div>
      </section>

      {/* KPI Grid */}
      <section className="space-y-3">
        <h2 className="text-lg font-semibold text-slate-900 dark:text-slate-100">Dataset Overview</h2>

        {loading ? (
          <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-3 gap-5">
            {Array.from({ length: 10 }).map((_, i) => (
              <div
                key={i}
                className="h-28 bg-white/70 dark:bg-slate-800/70 rounded-2xl border border-slate-200 dark:border-slate-700 animate-pulse"
              />
            ))}
          </div>
        ) : error ? (
          <div className="rounded-2xl border border-red-300 dark:border-red-700 bg-red-50/80 dark:bg-red-900/30 p-6">
            <p className="text-red-700 dark:text-red-200">{error}</p>
          </div>
        ) : stats ? (
          <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-3 gap-5">
            <BigStat
              title="Players"
              icon={<Users className="w-5 h-5" />}
              value={playersAnim.toLocaleString()}
            />
            <BigStat
              title="Cards seen"
              icon={<LineChart className="w-5 h-5" />}
              value={cardDrawsAnim.toLocaleString()}
            />
            <BigStat
              title="Greeneries placed"
              icon={<TreePine className="w-5 h-5" />}
              value={greeneriesAnim.toLocaleString()}
            />
            <BigStat
              title="Cities built"
              icon={<Building className="w-5 h-5" />}
              value={citiesAnim.toLocaleString()}
            />
            <BigStat
              title="Awards funded"
              icon={<Trophy className="w-5 h-5" />}
              value={awardsAnim.toLocaleString()}
            />
            <BigStat
              title="Milestones claimed"
              icon={<Target className="w-5 h-5" />}
              value={milestonesAnim.toLocaleString()}
            />
          </div>
        ) : null}
      </section>
    </div>
  );
}
