package dev.tfdeck.kiosk

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonObject

/** protocol/fixtures 의 예제 메시지 */
fun fixture(name: String): ByteArray =
    checkNotNull(object {}.javaClass.getResourceAsStream("/$name")) { "fixture 가 없다: $name" }.readBytes()

fun json(body: ByteArray): JsonObject = Json.parseToJsonElement(body.decodeToString()).jsonObject
