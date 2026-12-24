package com.amrly02.elnino

import java.io.IOException
import java.net.InetSocketAddress
import java.net.Socket

object PayloadSender {

    fun send(host: String, port: Int, payload: ByteArray, onProgress: (Int) -> Unit): Result<Unit> {
        return try {
            val socket = Socket()
            socket.connect(InetSocketAddress(host, port), 5000)
            socket.soTimeout = 10000
            val out = socket.getOutputStream()

            val chunkSize = 4096
            var sent = 0
            while (sent < payload.size) {
                val end = minOf(sent + chunkSize, payload.size)
                out.write(payload, sent, end - sent)
                sent = end
                onProgress((sent * 100) / payload.size)
            }
            out.flush()
            socket.close()
            Result.success(Unit)
        } catch (e: IOException) {
            Result.failure(e)
        }
    }
}
