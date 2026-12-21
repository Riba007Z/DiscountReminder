import React, { useMemo, useState } from 'react';
import { Trash2 } from 'lucide-react';
import { formatMoney, type PricePoint, type SourceHistoryPayload } from '../types';

type RangeKey = '7D' | '30D' | '90D' | 'All';

interface PriceChartProps {
  primaryLabel: string;
  primaryColor: string;
  currency: string;
  points: PricePoint[];
  sources: SourceHistoryPayload[];
  targetPriceCents?: number | null;
  onSetTargetPrice: (priceCents: number | null) => void;
  onDeleteSource: (sourceId: number) => void;
}

const RANGES: RangeKey[] = ['7D', '30D', '90D', 'All'];

export function PriceChart({
  primaryLabel,
  primaryColor,
  currency,
  points,
  sources,
  targetPriceCents,
  onSetTargetPrice,
  onDeleteSource
}: PriceChartProps) {
  const [range, setRange] = useState<RangeKey>('All');
  const [hoverPriceCents, setHoverPriceCents] = useState<number | null>(null);
  const [hoverY, setHoverY] = useState<number | null>(null);

  const cutoffIso = useMemo(() => {
    if (range === 'All') return null;
    const days = range === '7D' ? 7 : range === '30D' ? 30 : 90;
    const d = new Date();
    d.setDate(d.getDate() - days);
    return d.toISOString().slice(0, 10);
  }, [range]);

  const filteredPrimary = useMemo(
    () => (cutoffIso ? points.filter((p) => p.recordedDate >= cutoffIso) : points),
    [points, cutoffIso]
  );

  const filteredSources = useMemo(
    () =>
      sources.map((s) => ({
        ...s,
        points: cutoffIso ? s.points.filter((p) => p.recordedDate >= cutoffIso) : s.points
      })),
    [sources, cutoffIso]
  );

  const allDates = useMemo(() => {
    const set = new Set<string>();
    filteredPrimary.forEach((p) => set.add(p.recordedDate));
    filteredSources.forEach((s) => s.points.forEach((p) => set.add(p.recordedDate)));
    return Array.from(set).sort();
  }, [filteredPrimary, filteredSources]);

  const priceStats = useMemo(() => {
    const vals: number[] = [];
    filteredPrimary.forEach((p) => vals.push(p.priceCents));
    filteredSources.forEach((s) => s.points.forEach((p) => vals.push(p.priceCents)));
    if (targetPriceCents && targetPriceCents > 0) vals.push(targetPriceCents);

    if (vals.length === 0) return { min: 0, max: 10000 };
    const rawMin = Math.min(...vals);
    const rawMax = Math.max(...vals);
    const pad = rawMax === rawMin ? Math.max(200, Math.round(rawMax * 0.08)) : Math.round((rawMax - rawMin) * 0.14);
    return {
      min: Math.max(0, rawMin - pad),
      max: rawMax + pad
    };
  }, [filteredPrimary, filteredSources, targetPriceCents]);

  const width = 640;
  const height = 220;
  const padL = 58;
  const padR = 16;
  const padT = 16;
  const padB = 28;
  const plotW = width - padL - padR;
  const plotH = height - padT - padB;

  const xForDate = (date: string): number => {
    if (allDates.length <= 1) return padL + plotW / 2;
    const idx = allDates.indexOf(date);
    return padL + (idx / Math.max(1, allDates.length - 1)) * plotW;
  };

  const yForPrice = (cents: number): number => {
    const span = Math.max(1, priceStats.max - priceStats.min);
    return padT + (1 - (cents - priceStats.min) / span) * plotH;
  };

  const priceForY = (y: number): number => {
    const clamped = Math.max(padT, Math.min(padT + plotH, y));
    const ratio = 1 - (clamped - padT) / plotH;
    return Math.round(priceStats.min + ratio * (priceStats.max - priceStats.min));
  };

  const handleSvgMove = (e: React.MouseEvent<SVGSVGElement>) => {
    const rect = e.currentTarget.getBoundingClientRect();
    const relY = ((e.clientY - rect.top) / rect.height) * height;
    if (relY < padT || relY > padT + plotH) {
      setHoverY(null);
      setHoverPriceCents(null);
      return;
    }
    setHoverY(relY);
    setHoverPriceCents(priceForY(relY));
  };

  const handleSvgClick = (e: React.MouseEvent<SVGSVGElement>) => {
    const rect = e.currentTarget.getBoundingClientRect();
    const relY = ((e.clientY - rect.top) / rect.height) * height;
    if (relY < padT || relY > padT + plotH) return;
    const clickedCents = priceForY(relY);
    if (clickedCents > 0) {
      onSetTargetPrice(clickedCents);
    }
  };

  const yTicks = [0, 0.25, 0.5, 0.75, 1].map((t) => {
    const val = Math.round(priceStats.min + (priceStats.max - priceStats.min) * t);
    return { y: yForPrice(val), val };
  });

  const buildPolyline = (pts: { recordedDate: string; priceCents: number }[]) =>
    pts.map((p) => `${xForDate(p.recordedDate).toFixed(1)},${yForPrice(p.priceCents).toFixed(1)}`).join(' ');

  return (
    <div className="card chart-card">
      <div className="chart-toolbar">
        <div className="chart-title">Price History</div>
        <div className="segmented">
          {RANGES.map((r) => (
            <button
              key={r}
              type="button"
              className={range === r ? 'seg-btn active' : 'seg-btn'}
              onClick={() => setRange(r)}
            >
              {r}
            </button>
          ))}
        </div>
      </div>

      <div className="chart-svg-wrap">
        <svg
          viewBox={`0 0 ${width} ${height}`}
          className="chart-svg"
          onMouseMove={handleSvgMove}
          onMouseLeave={() => {
            setHoverY(null);
            setHoverPriceCents(null);
          }}
          onClick={handleSvgClick}
        >
          {yTicks.map((tick) => (
            <g key={tick.val}>
              <line
                x1={padL}
                y1={tick.y}
                x2={width - padR}
                y2={tick.y}
                stroke="var(--chart-grid)"
                strokeWidth="1"
              />
              <text
                x={padL - 8}
                y={tick.y + 4}
                textAnchor="end"
                fontSize="10.5"
                fill="var(--muted)"
              >
                {formatMoney(tick.val, currency).replace(/\.00|,\d\d/, '')}
              </text>
            </g>
          ))}

          {allDates.length > 0 && (
            <>
              <text x={xForDate(allDates[0])} y={height - 8} textAnchor="start" fontSize="10.5" fill="var(--muted)">
                {allDates[0].slice(5)}
              </text>
              {allDates.length > 1 && (
                <text
                  x={xForDate(allDates[allDates.length - 1])}
                  y={height - 8}
                  textAnchor="end"
                  fontSize="10.5"
                  fill="var(--muted)"
                >
                  {allDates[allDates.length - 1].slice(5)}
                </text>
              )}
            </>
          )}

          {targetPriceCents != null && targetPriceCents > 0 && (
            <g>
              <line
                x1={padL}
                y1={yForPrice(targetPriceCents)}
                x2={width - padR}
                y2={yForPrice(targetPriceCents)}
                stroke="#f59e0b"
                strokeWidth="1.5"
                strokeDasharray="6 4"
              />
              <rect
                x={width - padR - 86}
                y={Math.max(2, yForPrice(targetPriceCents) - 18)}
                width="86"
                height="16"
                rx="4"
                fill="#f59e0b"
              />
              <text
                x={width - padR - 43}
                y={Math.max(13, yForPrice(targetPriceCents) - 7)}
                textAnchor="middle"
                fontSize="9.5"
                fontWeight="600"
                fill="#140e08"
              >
                Target {formatMoney(targetPriceCents, currency)}
              </text>
            </g>
          )}

          {filteredSources.map((s) =>
            s.points.length > 1 ? (
              <polyline
                key={s.source.id}
                fill="none"
                stroke={s.source.colorHex || '#3898ff'}
                strokeWidth="2"
                strokeLinejoin="round"
                points={buildPolyline(s.points)}
              />
            ) : (
              s.points.map((p) => (
                <circle
                  key={`${s.source.id}-${p.id}`}
                  cx={xForDate(p.recordedDate)}
                  cy={yForPrice(p.priceCents)}
                  r="4"
                  fill={s.source.colorHex || '#3898ff'}
                />
              ))
            )
          )}

          {filteredPrimary.length > 1 ? (
            <polyline
              fill="none"
              stroke={primaryColor}
              strokeWidth="2.5"
              strokeLinejoin="round"
              points={buildPolyline(filteredPrimary)}
            />
          ) : null}

          {filteredPrimary.map((p) => (
            <circle
              key={p.id}
              cx={xForDate(p.recordedDate)}
              cy={yForPrice(p.priceCents)}
              r={filteredPrimary.length === 1 ? 5 : 3}
              fill={primaryColor}
            />
          ))}

          {hoverY != null && hoverPriceCents != null && (
            <g>
              <line
                x1={padL}
                y1={hoverY}
                x2={width - padR}
                y2={hoverY}
                stroke="var(--muted)"
                strokeWidth="1"
                strokeDasharray="3 3"
              />
              <rect x={padL + 6} y={Math.max(2, hoverY - 18)} width="118" height="16" rx="4" fill="var(--surface-elevated)" stroke="var(--border)" />
              <text x={padL + 65} y={Math.max(13, hoverY - 7)} textAnchor="middle" fontSize="9.5" fill="var(--text)">
                Set target {formatMoney(hoverPriceCents, currency)}
              </text>
            </g>
          )}
        </svg>
      </div>

      <div className="chart-hint-row">
        <div className="legend">
          <span className="legend-pill">
            <i className="dot" style={{ background: primaryColor }} />
            <span>{primaryLabel}</span>
          </span>
          {sources.map((s) => (
            <span className="legend-pill" key={s.source.id}>
              <i className="dot" style={{ background: s.source.colorHex || '#3898ff' }} />
              <span>
                {s.source.sourceName}
                {s.source.currentPriceCents != null ? ` (${formatMoney(s.source.currentPriceCents, s.source.currency)})` : ''}
              </span>
              <button
                type="button"
                className="icon-tiny-btn"
                title="Remove store from chart"
                onClick={() => onDeleteSource(s.source.id)}
              >
                <Trash2 size={12} />
              </button>
            </span>
          ))}
        </div>
        <span className="muted-sm">Click chart to set target alert</span>
      </div>
    </div>
  );
}
