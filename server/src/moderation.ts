/** Lọc nội dung bằng OpenAI Moderation API. Thiếu cấu hình hoặc API lỗi thì từ chối nội dung. */
export type ModerationInfo = { enabled: boolean; flagged: boolean; categories: string[] };

const API = "https://api.openai.com/v1/moderations";
const unavailable: ModerationInfo = { enabled: false, flagged: true, categories: ["unavailable"] };

export async function moderateText(
  env: { OPENAI_API_KEY?: string; OPENAI_MODERATION_URL?: string },
  text: string,
): Promise<ModerationInfo> {
  if (!env.OPENAI_API_KEY) return unavailable;
  try {
    const res = await fetch(env.OPENAI_MODERATION_URL || API, {
      method: "POST",
      headers: { Authorization: `Bearer ${env.OPENAI_API_KEY}`, "Content-Type": "application/json" },
      body: JSON.stringify({ model: "omni-moderation-latest", input: text.slice(0, 4000) }),
    });
    if (!res.ok) {
      console.error("Moderation API returned status", res.status);
      return unavailable;
    }
    const data = (await res.json()) as { results?: { flagged?: boolean; categories?: Record<string, boolean> }[] };
    const r = data.results?.[0];
    if (!r) return unavailable;
    const categories = Object.entries(r?.categories ?? {}).filter(([, on]) => on).map(([name]) => name);
    return { enabled: true, flagged: r?.flagged === true, categories };
  } catch (error) {
    console.error("Moderation API request failed", error);
    return unavailable;
  }
}

/** Câu thông báo cho người dùng khi nội dung bị chặn. */
export function moderationReason(info: ModerationInfo): string {
  if (!info.enabled || info.categories.includes("unavailable"))
    return "Bộ lọc nội dung hiện không khả dụng. Hãy thử lại sau.";
  const names: Record<string, string> = {
    harassment: "quấy rối", "harassment/threatening": "đe doạ", hate: "thù địch", "hate/threatening": "thù địch",
    "self-harm": "tự hại", "self-harm/intent": "tự hại", "self-harm/instructions": "tự hại",
    sexual: "khiêu dâm", "sexual/minors": "xâm hại trẻ em", violence: "bạo lực", "violence/graphic": "bạo lực",
    illicit: "bất hợp pháp", "illicit/violent": "bất hợp pháp",
  };
  const labels = [...new Set(info.categories.map((c) => names[c] ?? c))];
  return labels.length > 0
    ? `Nội dung có thể vi phạm quy tắc cộng đồng (${labels.slice(0, 3).join(", ")}). Hãy sửa lại rồi thử tiếp.`
    : "Nội dung có thể vi phạm quy tắc cộng đồng. Hãy sửa lại rồi thử tiếp.";
}
