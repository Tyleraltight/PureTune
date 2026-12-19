using System.Net;
using System.Net.Http;
using System.Text.Json;
using CloudLitePlayer.Models;
using CloudLitePlayer.Services;

internal static partial class Program
{
    private static async Task RunCommentProtocolChecks()
    {
        await Run("NetEase hot and latest song/album comments paginate, fallback and truncate replies", async () =>
        {
            var paths = new List<string>();
            int hotCalls = 0;
            var longReply = new string('赞', 160);
            var handler = new Fake((request, _, _) =>
            {
                string path = request.RequestUri!.AbsolutePath;
                paths.Add(path);

                if (path.EndsWith("/hotcomments/R_SO_4_186016", StringComparison.Ordinal))
                {
                    hotCalls++;
                    if (hotCalls == 1)
                    {
                        return Task.FromResult(Json(new
                        {
                            code = 200,
                            total = 25000,
                            hasMore = true,
                            hotComments = new[]
                            {
                                new
                                {
                                    commentId = 1001L,
                                    content = "  热评第一条  ",
                                    time = 1700000000000L,
                                    likedCount = 12345,
                                    replyCount = 42,
                                    user = new { nickname = "听友甲", avatarUrl = "http://p1.music.126.net/a.jpg" },
                                    ipLocation = new { location = "浙江" },
                                    beReplied = new[]
                                    {
                                        new { content = longReply, user = new { nickname = "原楼" } }
                                    }
                                }
                            }
                        }));
                    }
                    // Second hot call returns empty to trigger page-0 fallback.
                    return Task.FromResult(Json(new { code = 200, total = 5, hasMore = false, hotComments = Array.Empty<object>() }));
                }

                if (path.EndsWith("/comments/R_SO_4_186016", StringComparison.Ordinal))
                {
                    return Task.FromResult(Json(new
                    {
                        code = 200,
                        total = 199,
                        more = true,
                        moreHot = false,
                        hotComments = new[]
                        {
                            new
                            {
                                commentId = 2001L,
                                content = "回退热评",
                                time = 1700000001000L,
                                likedCount = 99,
                                user = new { nickname = "乙", avatarUrl = "https://p2.music.126.net/b.jpg" }
                            }
                        },
                        comments = new[]
                        {
                            new
                            {
                                commentId = 3001L,
                                content = "最新评论",
                                time = 1700000002000L,
                                likedCount = 0,
                                user = new { nickname = "丙", avatarUrl = "" }
                            }
                        }
                    }));
                }

                if (path.EndsWith("/hotcomments/R_AL_3_18905", StringComparison.Ordinal))
                {
                    return Task.FromResult(Json(new
                    {
                        code = 200,
                        total = 105,
                        hasMore = false,
                        hotComments = new[]
                        {
                            new
                            {
                                commentId = "4001",
                                content = "专辑热评",
                                time = 1700000003000L,
                                likedCount = 5,
                                user = new { nickname = "专辑迷", avatarUrl = "" }
                            }
                        }
                    }));
                }

                return Task.FromResult(Json(new { code = 404 }, HttpStatusCode.NotFound));
            });

            using var client = Client(handler);
            var hot = await client.GetCommentsAsync(CommentTargetType.Song, 186016, CommentSortMode.Hot, pageIndex: 0, pageSize: 20);
            Check(hot.Items.Count == 1 && hot.TotalCount == 25000 && hot.HasMore, "NetEase hot song metadata");
            Check(hot.Items[0].Content == "热评第一条" && hot.Items[0].AvatarUrl.StartsWith("https://", StringComparison.Ordinal), "NetEase hot content and https avatar");
            Check(hot.Items[0].RepliedSummary.Length == CommentText.MaxRepliedLength && hot.Items[0].RepliedSummary.EndsWith('…'), "NetEase beReplied truncated to 120 chars");
            Check(hot.Items[0].LikedCountText == "1.2万", "NetEase liked count formatted");

            var fallback = await client.GetCommentsAsync(CommentTargetType.Song, 186016, CommentSortMode.Hot, pageIndex: 0, pageSize: 20);
            Check(fallback.Items.Count == 1 && fallback.Items[0].CommentId == "2001", "NetEase page-0 hot fallback");

            var latest = await client.GetCommentsAsync(CommentTargetType.Song, 186016, CommentSortMode.Latest, pageIndex: 1, pageSize: 20);
            Check(latest.Items.Count == 1 && latest.Items[0].CommentId == "3001" && latest.HasMore && latest.PageIndex == 1, "NetEase latest pagination");

            var album = await client.GetCommentsAsync(CommentTargetType.Album, 18905, CommentSortMode.Hot, pageIndex: 0, pageSize: 20);
            Check(album.Items.Count == 1 && album.Items[0].CommentId == "4001" && paths.Any(p => p.EndsWith("/hotcomments/R_AL_3_18905", StringComparison.Ordinal)),
                "NetEase album threadId");
        });

        await Run("QQ comments resolve IDs, enforce HotType=1 and PicEnable=0, pass cursor and extract SubComments", async () =>
        {
            var seenMethods = new List<string>();
            var handler = new Fake((_, body, _) =>
            {
                using var doc = JsonDocument.Parse(body);
                var req = doc.RootElement.GetProperty("req_1");
                string method = req.GetProperty("method").GetString()!;
                var param = req.GetProperty("param");
                seenMethods.Add(method);

                if (method == "get_song_detail_yqq")
                {
                    Check(param.GetProperty("song_mid").GetString() == "0039MnYb0qxYhV", "QQ song mid lookup");
                    return Task.FromResult(Json(new { req_1 = new { code = 0, data = new { track_info = new { id = 97773L } } } }));
                }
                if (method == "GetAlbumDetail")
                {
                    Check(param.GetProperty("albumMid").GetString() == "000MkMni19ClKG", "QQ album mid lookup");
                    return Task.FromResult(Json(new { req_1 = new { code = 0, data = new { basicInfo = new { albumID = 8220L } } } }));
                }
                if (method == "GetHotCommentList")
                {
                    Check(param.GetProperty("HotType").GetInt32() == 1, "QQ HotType must be 1");
                    Check(param.GetProperty("PicEnable").GetInt32() == 0, "QQ PicEnable must be 0");
                    int bizType = param.GetProperty("BizType").GetInt32();
                    string bizId = param.GetProperty("BizId").GetString()!;
                    Check((bizType == 1 && bizId == "97773") || (bizType == 2 && bizId == "8220"), "QQ resolved BizType/BizId");
                    return Task.FromResult(Json(new
                    {
                        req_1 = new
                        {
                            code = 0,
                            data = new
                            {
                                CommentList = new
                                {
                                    Total = 3963,
                                    Comments = new[]
                                    {
                                        new
                                        {
                                            CmId = "1!abc",
                                            SeqNo = "seq-100",
                                            Nick = "QQ听友",
                                            Avatar = "http://pic6.y.qq.com/avatar/140",
                                            Content = "QQ热评正文",
                                            PubTime = 1700000000L,
                                            PraiseNum = 5500,
                                            ReplyCnt = 3,
                                            Location = "广东",
                                            SubComments = new[]
                                            {
                                                new { Nick = "回复者", Content = "第一条子评论\n换行" }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }));
                }
                if (method == "GetNewCommentList")
                {
                    Check(param.GetProperty("PicEnable").GetInt32() == 0, "QQ latest PicEnable must be 0");
                    Check(param.GetProperty("LastCommentSeqNo").GetString() == "seq-100", "QQ cursor propagated");
                    Check(param.GetProperty("PageNum").GetInt32() == 1, "QQ PageNum propagated");
                    return Task.FromResult(Json(new
                    {
                        req_1 = new
                        {
                            code = 0,
                            data = new
                            {
                                CommentList = new
                                {
                                    Total = 100,
                                    Comments = new[]
                                    {
                                        new
                                        {
                                            CmId = "1!def",
                                            SeqNo = "seq-200",
                                            Nick = "新听友",
                                            Avatar = "",
                                            Content = "第二页评论",
                                            PubTime = 1700000100L,
                                            PraiseNum = 1,
                                            ReplyCnt = 0,
                                            Location = ""
                                        }
                                    }
                                }
                            }
                        }
                    }));
                }
                return Task.FromResult(Json(new { req_1 = new { code = -1 } }));
            });

            using var qq = new QQMusicApiClient(handler);
            var songHot = await qq.GetCommentsAsync(CommentTargetType.Song, 0, "0039MnYb0qxYhV", CommentSortMode.Hot, pageIndex: 0, pageSize: 1);
            Check(songHot.Items.Count == 1 && songHot.TotalCount == 3963 && songHot.HasMore && songHot.NextCursor == "seq-100", "QQ song hot pagination");
            Check(songHot.Items[0].TimeMs == 1700000000000L, "QQ seconds converted to ms");
            Check(songHot.Items[0].RepliedSummary == "回复者：第一条子评论 换行", "QQ SubComments summary extracted");
            Check(songHot.Items[0].AvatarUrl.StartsWith("https://", StringComparison.Ordinal), "QQ avatar upgraded to https");

            var songLatest = await qq.GetCommentsAsync(CommentTargetType.Song, 97773, null, CommentSortMode.Latest, pageIndex: 1, pageSize: 1, cursor: "seq-100");
            Check(songLatest.Items.Count == 1 && songLatest.NextCursor == "seq-200" && songLatest.HasMore, "QQ latest cursor pagination");

            var albumHot = await qq.GetCommentsAsync(CommentTargetType.Album, 0, "000MkMni19ClKG", CommentSortMode.Hot, pageIndex: 0, pageSize: 20);
            Check(albumHot.Items.Count == 1 && !albumHot.HasMore, "QQ album ID resolved and HasMore false when page underfilled");
            Check(seenMethods.Contains("get_song_detail_yqq") && seenMethods.Contains("GetAlbumDetail"), "QQ ID resolution endpoints called");
        });

        await Run("comment requests propagate caller cancellation cleanly", async () =>
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var handler = new Fake((_, _, _) => throw new InvalidOperationException("Should not hit network when already cancelled."));
            using var netease = Client(handler);
            await Throws<OperationCanceledException>(() => netease.GetCommentsAsync(CommentTargetType.Song, 186016, CommentSortMode.Hot, ct: cts.Token));
            using var qq = new QQMusicApiClient(handler);
            await Throws<OperationCanceledException>(() => qq.GetCommentsAsync(CommentTargetType.Song, 97773, null, CommentSortMode.Hot, ct: cts.Token));
            Check(handler.Calls == 0, "no HTTP call made on pre-cancelled token");
        });
    }
}
