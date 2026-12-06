import java.io.*
import java.util.*

fun main() {
    val br = BufferedReader(InputStreamReader(System.`in`))
    val t = br.readLine().trim().toInt()
    val sb = StringBuilder()

    repeat(t) {
        val st = StringTokenizer(br.readLine())
        val n = st.nextToken().toInt()
        val m = st.nextToken().toInt()
        val k = st.nextToken().toInt()

        val per = n / k                       
        val win = minOf(m, per)              
        val rest = m - win                    
        val other = (rest + k - 2) / (k - 1)  
        sb.append(win - other).append('\n')
    }
    print(sb)
}