/** Lọc nội dung bằng OpenAI Moderation API. Không có OPENAI_API_KEY thì bỏ qua (không chặn). */
export type ModerationInfo = { enabled: boolean; flagged: boolean; categories: string[] };

const API = "https://api.openai.com/v1/moderations";

export async function moderateText(env: { OPENAI_API_KEY?: string }, text: string): Promise<ModerationInfo> {
  if (!env.OPENAI_API_KEY) return { enabled: false, flagged: false, categories: [] };
  try {
    const res = await fetch(API, {
      method: "POST",
      headers: { Authorization: `Bearer ${env.OPENAI_API_KEY}`, "Content-Type": "application/json" },
      body: JSON.stringify({ model: "omni-moderation-latest", input: text.slice(0, 4000) }),
    });
    if (!res.ok) return { enabled: true, flagged: false, categories: [] };
    const data = (await res.json()) as { results?: { flagged?: boolean; categories?: Record<string, boolean> }[] };
    const r = data.results?.[0];
    const categories = Object.entries(r?.categories ?? {}).filter(([, on]) => on).map(([name]) => name);
    return { enabled: true, flagged: r?.flagged === true, categories };
  } catch {
    // Lỗi mạng/API: không chặn người chơi.
    return { enabled: true, flagged: false, categories: [] };
  }
}

/** Câu thông báo cho người dùng khi nội dung bị chặn. */
export function moderationReason(info: ModerationInfo): string {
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
