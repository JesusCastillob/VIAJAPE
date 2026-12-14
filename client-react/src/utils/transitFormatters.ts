export function formatSecondsToClock(secondsFromMidnight: number): string {
  const normalized = ((secondsFromMidnight % 86400) + 86400) % 86400;
  const hours = Math.floor(normalized / 3600);
  const minutes = Math.floor((normalized % 3600) / 60);
  return `${String(hours).padStart(2, "0")}:${String(minutes).padStart(2, "0")}`;
}

export function formatDurationMinutes(totalSeconds: number): string {
  const mins = Math.max(1, Math.round(totalSeconds / 60));
  if (mins < 60) return `${mins} min`;
  const hours = Math.floor(mins / 60);
  const remMins = mins % 60;
  return remMins === 0 ? `${hours} h` : `${hours} h ${remMins} min`;
}

export function formatCurrency(amount: number, currency = "PEN"): string {
  return new Intl.NumberFormat("es-PE", {
    style: "currency",
    currency,
    minimumFractionDigits: 2,
  }).format(amount);
}

export function formatCategoryLabel(category: string): string {
  switch (category) {
    case "FASTEST":
      return "Más rápida";
    case "CHEAPEST":
      return "Más económica";
    case "FEWEST_TRANSFERS":
      return "Menos transbordos";
    default:
      return "Alternativa";
  }
}
