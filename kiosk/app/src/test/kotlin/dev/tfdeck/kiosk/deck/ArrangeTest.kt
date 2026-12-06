package dev.tfdeck.kiosk.deck

import dev.tfdeck.kiosk.fixture
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Test

/** protocol/fixtures/arrange.json 의 경우들. 다시 놓기(refit)는 방향을 바꾸는 handler 만 하므로 뺀다. */
class ArrangeTest {
    private fun JsonElement.int(name: String) = jsonObject[name]!!.jsonPrimitive.int

    private fun key(e: JsonElement) = e.jsonObject.let {
        Key(it["id"]!!.jsonPrimitive.content, it["x"]?.jsonPrimitive?.int ?: 0, it["y"]?.jsonPrimitive?.int ?: 0, e.int("w"), e.int("h"))
    }

    private fun pages(e: JsonElement) = e.jsonArray.map { p -> Page(p.jsonArray.map(::key)) }

    @Test
    fun `배치 규칙의 예제와 같은 결과를 낸다`() {
        val cases = Json.parseToJsonElement(fixture("arrange.json").decodeToString()).jsonObject["cases"]!!.jsonArray
        var ran = 0
        for (case in cases) {
            val name = case.jsonObject["name"]!!.jsonPrimitive.content
            val columns = case.int("columns")
            val rows = case.int("rows")
            val before = pages(case.jsonObject["pages"]!!)
            val (op, a) = case.jsonObject["op"]!!.jsonObject.entries.single()
            fun find(id: String) = before.withIndex().first { (_, p) -> p.keys.any { it.id == id } }.let { (i, p) -> i to p.keys.first { it.id == id } }
            fun without(id: String) = before.map { p -> Page(p.keys.filter { it.id != id }) }
            val result = when (op) {
                "move" -> {
                    val (from, k) = find(a.jsonObject["id"]!!.jsonPrimitive.content)
                    val to = a.int("page")
                    val moved = k.copy(x = a.int("x"), y = a.int("y"))
                    if (from == to) Arrange.place(before, columns, rows, to, moved, vacated = k)
                    else Arrange.place(without(k.id), columns, rows, to, moved)
                }
                "resize" -> {
                    val (p, k) = find(a.jsonObject["id"]!!.jsonPrimitive.content)
                    Arrange.place(before, columns, rows, p, k.copy(w = a.int("w"), h = a.int("h")), resize = true)
                }
                "add" -> Arrange.place(before, columns, rows, a.int("page"), key(a.jsonObject["key"]!!))
                "add_first" -> before.toMutableList().let {
                    Arrange.putFrom(it, columns, rows, a.int("page"), key(a.jsonObject["key"]!!))
                    Arrange.Result(it, 0)
                }
                "send" -> without(a.jsonObject["id"]!!.jsonPrimitive.content).toMutableList().let {
                    Arrange.putFrom(it, columns, rows, a.int("page"), find(a.jsonObject["id"]!!.jsonPrimitive.content).second)
                    Arrange.Result(it, 0)
                }
                "refit" -> continue
                else -> error("모르는 경우: $op")
            }
            val expect = case.jsonObject["expect"]!!
            assertEquals(name, pages(expect.jsonObject["pages"]!!), result.pages)
            assertEquals(name, expect.int("overflow"), result.moved)
            ran++
        }
        assertEquals(16, ran)
    }
}
