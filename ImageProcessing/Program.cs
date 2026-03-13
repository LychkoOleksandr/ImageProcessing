using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MedianFilterProject
{
    internal class Program
    {
        private static void Main()
        {
            Console.WriteLine("=== Median Filter Tool ===");
            while (true)
            {
                Console.WriteLine("\n==================================================");
                
                string inputPath = SelectImage();
                if (!File.Exists(inputPath))
                {
                    Console.WriteLine($"Error: File '{inputPath}' not found. Please ensure the files exist in the output directory.");
                    continue;
                }

                int radius = GetValidInput("Enter filter radius R: ", 1, 10, 1);

                int maxCores = GetValidInput("Enter the number of cores for parallel processing: ", 1, Environment.ProcessorCount, Environment.ProcessorCount);

                RunFilterTool(inputPath, radius, maxCores);

                Console.WriteLine("\nPress Enter to run another test, or type any symbol to quit");
                string choice = Console.ReadLine()!;
                if (choice.Trim().ToLower() != "")
                {
                    break;
                }
            }
        }
        
        private static string SelectImage()
        {
            Console.WriteLine("Select image resolution:");
            Console.WriteLine("1. 1920x1080 (FullHD)");
            Console.WriteLine("2. 2560x1600 (2.5K)");
            Console.WriteLine("3. 3840x2160 (4K)");
            Console.Write("Enter your choice (1-3) [Default: 2]: ");
            
            string choice = Console.ReadLine()!;
            return choice switch
            {
                "1" => "input_1920_1080.jpg",
                "3" => "input_3840_2160.jpg",
                _ => "input_2560_1600.jpg"
            };
        }

        private static int GetValidInput(string prompt, int minValue, int maxValue, int defaultValue)
        {
            Console.Write("\n" + prompt);
            if (!int.TryParse(Console.ReadLine(), out int value) || value < minValue || value > maxValue)
            {
                Console.WriteLine($"Invalid input. Defaulting to: {defaultValue}");
                return defaultValue;
            }
            return value;
        }

        private static void RunFilterTool(string inputPath, int R, int maxCores)
        {
            const string noisyPath = "input_with_noise.jpg";
            const string outputSeqPath = "output_sequential.jpg";
            const string outputParPath = "output_parallel.jpg";
            
            using Bitmap originalImage = new(inputPath);
            Console.WriteLine($"Image loaded: {originalImage.Width}x{originalImage.Height} from {inputPath}");

            Console.WriteLine("Generating 5% Salt-and-Pepper noise...");
            using Bitmap noisyImage = AddSaltAndPepperNoise(originalImage, 0.05);
            noisyImage.Save(noisyPath, ImageFormat.Jpeg);

            Console.WriteLine($"Settings: Radius R = {R}, Window = {2 * R + 1}x{2 * R + 1}");
            Console.WriteLine("--------------------------------------------------");

            Console.WriteLine("Running Sequential Median Filter...");
            Stopwatch sw = Stopwatch.StartNew();
            using Bitmap resSeq = ApplyMedianFilter(noisyImage, R, useParallel: false, maxCores: 1);
            sw.Stop();
            long seqTime = sw.ElapsedMilliseconds;
            resSeq.Save(outputSeqPath, ImageFormat.Jpeg);
            Console.WriteLine($"Sequential Time: {seqTime} ms");

            Console.WriteLine($"Running Parallel Median Filter (Cores: {maxCores})...");
            sw.Restart();
            using Bitmap resPar = ApplyMedianFilter(noisyImage, R, useParallel: true, maxCores: maxCores);
            sw.Stop();
            long parTime = sw.ElapsedMilliseconds;
            resPar.Save(outputParPath, ImageFormat.Jpeg);
            Console.WriteLine($"Parallel Time: {parTime} ms");

            double speedup = (double)seqTime / parTime;
            Console.WriteLine("--------------------------------------------------");
            Console.WriteLine($"Speedup Achieved: {speedup:F2}x");
        }

        private static Bitmap ApplyMedianFilter(Bitmap source, int R, bool useParallel, int maxCores)
        {
            int width = source.Width;
            int height = source.Height;
            int windowSize = (2 * R + 1) * (2 * R + 1);
            int medianIndex = windowSize / 2;

            Bitmap result = new(width, height, PixelFormat.Format32bppArgb);
            Rectangle rect = new(0, 0, width, height);
            
            BitmapData srcData = source.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            BitmapData resData = result.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);

            try
            {
                int stride = srcData.Stride;
                byte[] srcBuf = new byte[Math.Abs(stride) * height];
                byte[] resBuf = new byte[srcBuf.Length];

                Marshal.Copy(srcData.Scan0, srcBuf, 0, srcBuf.Length);

                if (useParallel)
                {
                    ParallelOptions options = new() { MaxDegreeOfParallelism = maxCores };
                    Parallel.For(0, height, options, y => 
                        ProcessRow(y, width, height, R, stride, windowSize, medianIndex, srcBuf, resBuf));
                }
                else
                {
                    for (int y = 0; y < height; y++)
                    {
                        ProcessRow(y, width, height, R, stride, windowSize, medianIndex, srcBuf, resBuf);
                    }
                }

                Marshal.Copy(resBuf, 0, resData.Scan0, resBuf.Length);
            }
            finally
            {
                source.UnlockBits(srcData);
                result.UnlockBits(resData);
            }

            return result;
        }

        private static void ProcessRow(int y, int width, int height, int R, int stride, int windowSize, int medianIndex, byte[] srcBuf, byte[] resBuf)
        {
            byte[] winR = new byte[windowSize];
            byte[] winG = new byte[windowSize];
            byte[] winB = new byte[windowSize];

            for (int x = 0; x < width; x++)
            {
                int k = 0;
                for (int wy = -R; wy <= R; wy++)
                {
                    for (int wx = -R; wx <= R; wx++)
                    {
                        int nx = Math.Clamp(x + wx, 0, width - 1);
                        int ny = Math.Clamp(y + wy, 0, height - 1);
                        int idx = ny * stride + nx * 4;

                        winB[k] = srcBuf[idx];
                        winG[k] = srcBuf[idx + 1];
                        winR[k] = srcBuf[idx + 2];
                        k++;
                    }
                }

                Array.Sort(winB);
                Array.Sort(winG);
                Array.Sort(winR);

                int resIdx = y * stride + x * 4;
                resBuf[resIdx] = winB[medianIndex];
                resBuf[resIdx + 1] = winG[medianIndex];
                resBuf[resIdx + 2] = winR[medianIndex];
                resBuf[resIdx + 3] = 255;
            }
        }

        private static Bitmap AddSaltAndPepperNoise(Bitmap source, double probability)
        {
            Bitmap noisy = new(source);
            Random rand = new();
            Rectangle rect = new(0, 0, noisy.Width, noisy.Height);
            BitmapData data = noisy.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            
            int bytes = Math.Abs(data.Stride) * noisy.Height;
            byte[] buffer = new byte[bytes];
            Marshal.Copy(data.Scan0, buffer, 0, bytes);

            for (int i = 0; i < buffer.Length; i += 4)
            {
                if (!(rand.NextDouble() < probability)) continue;
                
                byte color = rand.Next(2) == 0 ? (byte)0 : (byte)255;
                buffer[i] = color; buffer[i + 1] = color; buffer[i + 2] = color;
            }

            Marshal.Copy(buffer, 0, data.Scan0, bytes);
            noisy.UnlockBits(data);
            return noisy;
        }
    }
}