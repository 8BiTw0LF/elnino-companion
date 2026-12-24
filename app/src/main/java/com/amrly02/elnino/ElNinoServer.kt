package com.amrly02.elnino

import android.content.res.AssetManager
import java.io.InputStream
import java.io.IOException
import java.net.ServerSocket
import java.net.Socket
import java.io.BufferedReader
import java.io.InputStreamReader
import java.io.OutputStream
import java.net.URLDecoder

class ElNinoServer(
    private val assets: AssetManager,
    private val port: Int = 8080
) {
    @Volatile private var running = false
    private var serverSocket: ServerSocket? = null
    private var serverThread: Thread? = null

    fun start() {
        if (running) return
        running = true
        serverThread = Thread {
            try {
                serverSocket = ServerSocket(port)
                while (running) {
                    try {
                        val client = serverSocket?.accept() ?: break
                        Thread { handleClient(client) }.start()
                    } catch (_: IOException) {
                        if (!running) break
                    }
                }
            } catch (e: IOException) {
                e.printStackTrace()
            }
        }
        serverThread?.isDaemon = true
        serverThread?.start()
    }

    fun stop() {
        running = false
        try { serverSocket?.close() } catch (_: IOException) {}
        serverThread?.interrupt()
    }

    private fun handleClient(socket: Socket) {
        try {
            socket.soTimeout = 10000
            val reader = BufferedReader(InputStreamReader(socket.getInputStream()))
            val requestLine = reader.readLine() ?: return
            val parts = requestLine.split(" ")
            if (parts.size < 2) return

            val rawPath = parts[1].split("?")[0]
            var path = URLDecoder.decode(rawPath, "UTF-8")
            if (path == "/") path = "/index.html"
            path = path.removePrefix("/")

            val output = socket.getOutputStream()

            try {
                val stream = assets.open("elnino/$path")
                val bytes = stream.readBytes()
                stream.close()
                sendResponse(output, 200, contentType(path), bytes)
            } catch (_: IOException) {
                val body = "404 Not Found".toByteArray()
                sendResponse(output, 404, "text/plain", body)
            }
        } catch (_: Exception) {
        } finally {
            try { socket.close() } catch (_: IOException) {}
        }
    }

    private fun sendResponse(out: OutputStream, status: Int, mime: String, body: ByteArray) {
        val statusText = if (status == 200) "OK" else "Not Found"
        val header = "HTTP/1.1 $status $statusText\r\n" +
                "Content-Type: $mime\r\n" +
                "Content-Length: ${body.size}\r\n" +
                "Access-Control-Allow-Origin: *\r\n" +
                "Connection: close\r\n\r\n"
        out.write(header.toByteArray())
        out.write(body)
        out.flush()
    }

    private fun contentType(path: String): String {
        return when {
            path.endsWith(".html") -> "text/html; charset=utf-8"
            path.endsWith(".css") -> "text/css; charset=utf-8"
            path.endsWith(".js") -> "application/javascript; charset=utf-8"
            path.endsWith(".png") -> "image/png"
            path.endsWith(".jpg") || path.endsWith(".jpeg") -> "image/jpeg"
            path.endsWith(".webp") -> "image/webp"
            path.endsWith(".elf") -> "application/octet-stream"
            path.endsWith(".json") -> "application/json"
            else -> "application/octet-stream"
        }
    }
}
