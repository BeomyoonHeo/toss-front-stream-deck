package dev.tfdeck.kiosk.deck

import kotlin.math.min

/**
 * 배치 규칙 (protocol/README.md 의 '배치 규칙'). handler 와 같은 결과를 내야 하므로
 * protocol/fixtures/arrange.json 으로 시험한다. 다시 놓기는 방향을 바꾸는 handler 만 한다.
 */
object Arrange {
    /** 바꾼 배치와 다음 쪽으로 넘긴 키 수 */
    class Result(val pages: List<Page>, val moved: Int)

    /**
     * 놓기: [key] 를 쪽 [page] 에 둔다. 겹친 키만 가장 가까운 빈자리로 비키고, 자리가 없으면 다음 쪽으로 넘긴다.
     * [vacated] 는 같은 쪽 안에서 옮길 때 그 키가 떠난 자리다. [resize] 면 왼쪽 위를 그대로 두고 크기만 자른다.
     */
    fun place(pages: List<Page>, columns: Int, rows: Int, page: Int, key: Key, vacated: Key? = null, resize: Boolean = false): Result {
        val m = if (resize) {
            key.copy(w = key.w.coerceIn(1, columns - key.x), h = key.h.coerceIn(1, rows - key.y))
        } else {
            val w = key.w.coerceIn(1, columns)
            val h = key.h.coerceIn(1, rows)
            key.copy(x = key.x.coerceIn(0, columns - w), y = key.y.coerceIn(0, rows - h), w = w, h = h)
        }
        val others = pages[page].keys.filter { it.id != m.id }
        val fixed = others.filterNot { it overlaps m }.toMutableList().apply { add(m) }
        val over = mutableListOf<Key>()
        for (d in others.filter { it overlaps m }.sortedWith(Reading)) {
            // 읽는 순서로 보므로, 점수가 같으면 먼저 본 자리가 남는다
            var best: Key? = null
            var bestScore = 0
            for (y in 0..rows - d.h) for (x in 0..columns - d.w) {
                val spot = d.copy(x = x, y = y)
                if (fixed.any { it overlaps spot }) continue
                val distance = (x - d.x) * (x - d.x) + (y - d.y) * (y - d.y)
                val score = distance * 2 + if (vacated != null && spot overlaps vacated) 0 else 1
                if (best == null || score < bestScore) {
                    best = spot
                    bestScore = score
                }
            }
            if (best != null) fixed += best else over += d
        }
        val out = pages.toMutableList()
        out[page] = Page(fixed.sortedWith(Reading))
        for (k in over) putFrom(out, columns, rows, page + 1, k)
        return Result(out, over.size)
    }

    /** 쪽 [page] 부터 차례로 첫 빈자리에 넣는다. 끝까지 없으면 맨 뒤에 빈 쪽을 만들어 넣는다. */
    fun putFrom(pages: MutableList<Page>, columns: Int, rows: Int, page: Int, key: Key) {
        val k = key.copy(w = min(key.w, columns), h = min(key.h, rows))
        var p = page
        while (true) {
            if (p == pages.size) pages += Page(emptyList())
            val spot = firstFree(pages[p].keys, columns, rows, k)
            if (spot != null) {
                pages[p] = Page((pages[p].keys + spot).sortedWith(Reading))
                return
            }
            p++
        }
    }

    /** 첫 빈자리에 놓은 [key]. 없으면 null. */
    private fun firstFree(keys: List<Key>, columns: Int, rows: Int, key: Key): Key? {
        for (y in 0..rows - key.h) for (x in 0..columns - key.w) {
            val spot = key.copy(x = x, y = y)
            if (keys.none { it overlaps spot }) return spot
        }
        return null
    }
}
